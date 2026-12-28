// 使用系统 Open XML 包与内置空白母版生成可编辑文档，PDF 在本机逐页识别并经隐私检查与外部资料包装后送往模型。
using System;
using System.Globalization;
using System.IO;
using System.IO.Packaging;
using System.Linq;
using System.Reflection;
using System.Security;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using Windows.Data.Pdf;
using Windows.Storage;
using Windows.Storage.Streams;

namespace Xiaosiyou {
    partial class DeskJob {
        partial void RegisterOffice() {
            if (!IsAdminEffective && String.IsNullOrEmpty(Record.Folder)) return;
            Tool("office", "target 新文件路径，value 为内容。docx 首行标题，xlsx 用制表符分列换行分行，pptx 用单独一行---分页，每页首行标题", Office);
            Tool("pdf", "target PDF 文件路径，value 从1开始的页码，本地OCR读取该页", Pdf);
        }

        async Task<string> Office(DeskStep step, CancellationToken token) {
            var path = ResolvePath(step.target, true, token);
            Require(!AssistantPrivacy.IsSensitiveFilePath(path), "禁止向敏感路径写入文档。");
            Check(token);
            Require(!File.Exists(path), "目标已存在，改用新名称。");
            await Task.Run(() => OfficeFile.Create(path, step.value, token), token);
            AddSafeStep("生成文档 · " + step.target);
            return "已生成并重新打开文件包 " + step.target;
        }

        async Task<string> Pdf(DeskStep step, CancellationToken token) {
            string path = ResolvePath(step.target, true, token);
            Require(!AssistantPrivacy.IsSensitiveFilePath(path), "禁止读取敏感路径的 PDF。");
            int page;
            Require(path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase), "仅支持 PDF。");
            Require(File.Exists(path), "PDF 文件不存在。");
            if (!int.TryParse(step.value, out page)) page = 1;

            bool confirmedBeforeOcr = false;
            if (!IsAdminEffective) {
                Confirm("本地 OCR 并发送此页文字到模型", path + " · 第 " + page + " 页", token);
                confirmedBeforeOcr = true;
            }

            var file = await StorageFile.GetFileFromPathAsync(path);
            var pdf = await PdfDocument.LoadFromFileAsync(file);
            Require(page >= 1 && page <= pdf.PageCount, "页码超出范围。");
            Check(token);
            using (var current = pdf.GetPage((uint)(page - 1)))
            using (var stream = new InMemoryRandomAccessStream()) {
                await current.RenderToStreamAsync(stream, new PdfPageRenderOptions { DestinationWidth = 1600 });
                stream.Seek(0);
                using (var reader = new DataReader(stream)) {
                    byte[] bytes = new byte[(int)stream.Size];
                    await reader.LoadAsync((uint)bytes.Length);
                    reader.ReadBytes(bytes);
                    Check(token);
                    string text = await WindowReader.Recognize(bytes);
                    Require(!String.IsNullOrWhiteSpace(text), "该页未识别到文字。");
                    string payload = "第 " + page + "/" + pdf.PageCount + " 页，OCR 需核对\n" + text;
                    // 普通模式已在 OCR 前弹窗确认；若 OCR 期间由 ADMIN 降级为普通，则在发送前补做确认。
                    bool needPostConfirm = !confirmedBeforeOcr && !IsAdminEffective;
                    return PrepareDataForModel(
                        payload,
                        "PDF OCR " + Path.GetFileName(path) + " 第" + page + "页",
                        needPostConfirm,
                        "本地 OCR 并发送此页文字到模型",
                        path + " · 第 " + page + " 页\n" + Text.Address().Host,
                        token);
                }
            }
        }
    }

    static class OfficeFile {
        const string Rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/";
        const string Mime = "application/vnd.openxmlformats-officedocument.";
        const string Sheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        static string Xml(string text) { return SecurityElement.Escape(XmlConvert.VerifyXmlChars(text)); }
        static Uri Part(string path) { return new Uri("/" + path, UriKind.Relative); }
        static void Put(PackagePart part, string xml) {
            using (var writer = new StreamWriter(part.GetStream(FileMode.Create, FileAccess.Write), new UTF8Encoding(false))) writer.Write(xml);
        }
        static PackagePart Add(Package package, string path, string mime, string xml) {
            var part = package.CreatePart(Part(path), Mime + mime + "+xml", CompressionOption.Normal);
            Put(part, xml);
            return part;
        }
        static void Word(Package package, string[] lines) {
            var xml = new StringBuilder("<w:document xmlns:w='http://schemas.openxmlformats.org/wordprocessingml/2006/main'><w:body>");
            for (int i = 0; i < lines.Length; i++) {
                xml.Append("<w:p><w:r>");
                if (i == 0) xml.Append("<w:rPr><w:b/><w:color w:val='453963'/><w:sz w:val='36'/></w:rPr>");
                xml.Append("<w:t xml:space='preserve'>" + Xml(lines[i]) + "</w:t></w:r></w:p>");
            }
            var main = Add(package, "word/document.xml", "wordprocessingml.document.main", xml + "</w:body></w:document>");
            package.CreateRelationship(main.Uri, TargetMode.Internal, Rel + "officeDocument");
        }
        static void Excel(Package package, string[] lines) {
            var book = Add(package, "xl/workbook.xml", "spreadsheetml.sheet.main", "<workbook xmlns='" + Sheet + "' xmlns:r='" + Rel.TrimEnd('/') + "'><sheets><sheet name='数据' sheetId='1' r:id='rId1'/></sheets></workbook>");
            package.CreateRelationship(book.Uri, TargetMode.Internal, Rel + "officeDocument");
            var xml = new StringBuilder("<worksheet xmlns='" + Sheet + "'><sheetFormatPr defaultColWidth='22' defaultRowHeight='18'/><sheetData>");
            foreach (string line in lines) {
                xml.Append("<row>");
                foreach (string v in line.Split('\t')) {
                    decimal number;
                    if (decimal.TryParse(v, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number)
                        && number.ToString(CultureInfo.InvariantCulture) == v && v.Length <= 15)
                        xml.Append("<c><v>" + v + "</v></c>");
                    else xml.Append("<c t='inlineStr'><is><t xml:space='preserve'>" + Xml(v) + "</t></is></c>");
                }
                xml.Append("</row>");
            }
            var sheet = Add(package, "xl/worksheets/sheet1.xml", "spreadsheetml.worksheet", xml + "</sheetData></worksheet>");
            book.CreateRelationship(sheet.Uri, TargetMode.Internal, Rel + "worksheet", "rId1");
        }
        static void Slides(Package package, string text) {
            var main = package.GetPart(Part("ppt/presentation.xml"));
            var doc = new XmlDocument();
            using (var stream = main.GetStream()) doc.Load(stream);
            var root = doc.DocumentElement;
            var ids = doc.CreateElement("p", "sldIdLst", root.NamespaceURI);
            root.InsertAfter(ids, root.FirstChild);
            int index = 0;
            foreach (string slide in text.Split(new[] { "\n---\n" }, StringSplitOptions.RemoveEmptyEntries)) {
                index++;
                var xml = new StringBuilder(@"<p:sld xmlns:p='http://schemas.openxmlformats.org/presentationml/2006/main' xmlns:a='http://schemas.openxmlformats.org/drawingml/2006/main'><p:cSld><p:spTree>
<p:nvGrpSpPr><p:cNvPr id='1' name=''/><p:cNvGrpSpPr/><p:nvPr/></p:nvGrpSpPr><p:grpSpPr/>
<p:sp><p:nvSpPr><p:cNvPr id='2' name='正文'/><p:cNvSpPr txBox='1'/><p:nvPr/></p:nvSpPr>
<p:spPr><a:xfrm><a:off x='800000' y='670000'/><a:ext cx='10592000' cy='5500000'/></a:xfrm><a:prstGeom prst='rect'><a:avLst/></a:prstGeom></p:spPr>
<p:txBody><a:bodyPr><a:normAutofit/></a:bodyPr><a:lstStyle/>");
                int row = 0;
                foreach (string line in slide.Trim().Split('\n')) {
                    bool heading = row++ == 0;
                    xml.Append("<a:p><a:pPr><a:spcAft><a:spcPts val='1800'/></a:spcAft></a:pPr><a:r><a:rPr lang='zh-CN' sz='" +
                        (heading ? "3400' b='1" : "2200") + "'><a:solidFill><a:srgbClr val='" + (heading ? "554775" : "28384C") +
                        "'/></a:solidFill></a:rPr><a:t>" + Xml(line) + "</a:t></a:r></a:p>");
                }
                var part = Add(package, "ppt/slides/slide" + index + ".xml", "presentationml.slide", xml + "</p:txBody></p:sp></p:spTree></p:cSld></p:sld>");
                part.CreateRelationship(Part("ppt/slideLayouts/slideLayout7.xml"), TargetMode.Internal, Rel + "slideLayout");
                var link = main.CreateRelationship(part.Uri, TargetMode.Internal, Rel + "slide");
                var node = doc.CreateElement("p", "sldId", root.NamespaceURI);
                node.SetAttribute("id", (255 + index).ToString());
                node.SetAttribute("id", Rel.TrimEnd('/'), link.Id);
                ids.AppendChild(node);
            }
            Put(main, root.OuterXml);
        }
        public static void Create(string path, string text, CancellationToken token) {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (String.IsNullOrWhiteSpace(text)) throw new InvalidDataException("文档内容为空。");
            text = text.Replace("\r\n", "\n");
            using (var data = new MemoryStream()) {
                if (ext == ".pptx") {
                    using (var blank = Assembly.GetExecutingAssembly().GetManifestResourceStream("assistant.pptx")) blank.CopyTo(data);
                    data.Position = 0;
                }
                using (var package = Package.Open(data, ext == ".pptx" ? FileMode.Open : FileMode.Create, FileAccess.ReadWrite)) {
                    switch (ext) {
                        case ".docx": Word(package, text.Split('\n')); break;
                        case ".xlsx": Excel(package, text.Split('\n')); break;
                        case ".pptx": Slides(package, text); break;
                        default: throw new InvalidDataException("使用 docx、xlsx 或 pptx。");
                    }
                }
                data.Position = 0;
                using (var check = Package.Open(data, FileMode.Open, FileAccess.Read))
                    if (!check.GetRelationshipsByType(Rel + "officeDocument").Any()) throw new InvalidDataException("文档没有主部件。");
                token.ThrowIfCancellationRequested();
                using (var dest = new FileStream(path, FileMode.CreateNew, FileAccess.Write)) data.WriteTo(dest);
            }
        }
    }
}
