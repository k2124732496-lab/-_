// 统一实际影响确认模型（四类影响 + 精确单次动作绑定 + 跨工具拒绝防绕过）与命令安全结构分析器。
// 严格兼容 C# 5（csc.exe v4.0.30319），纯静态无 UI 依赖，可直接离线回归测试。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace Xiaosiyou {
    public enum ImpactKind {
        None = 0,
        OutboundSend = 1,
        PublicPublish = 2,
        PermanentDelete = 3,
        Payment = 4
    }

    public enum CommandSafetyKind {
        VerifiableNormal = 0,
        RequiresImpactConfirm = 1,
        RequiresElevation = 2,
        UnverifiableManual = 3
    }

    // 单个具备实际影响的待确认动作，Signature() 对所有关键字段做精确长度前缀绑定。
    public sealed class ImpactAction {
        public ImpactKind Kind;
        public string Tool;
        public string Target;
        public string Content;
        public string Amount;
        public string WindowTitle;
        public long WindowHandle;
        public string IntentKey;

        public string KindLabel() {
            return AssistantPolicy.ImpactLabel(Kind);
        }

        // 基于 Kind|Tool|Target|Content|Amount|WindowTitle|WindowHandle 生成确定性单射绑定签名。
        // 任一字段（含空白或分隔符）变化都会改变签名，从而强制重新向用户确认。
        public string Signature() {
            var sb = new StringBuilder();
            sb.Append(((int)Kind).ToString(CultureInfo.InvariantCulture));
            AppendPart(sb, Tool);
            AppendPart(sb, Target);
            AppendPart(sb, Content);
            AppendPart(sb, Amount);
            AppendPart(sb, WindowTitle);
            sb.Append('|');
            sb.Append(WindowHandle.ToString(CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        static void AppendPart(StringBuilder sb, string value) {
            string text = value ?? "";
            sb.Append('|');
            sb.Append(text.Length.ToString(CultureInfo.InvariantCulture));
            sb.Append(':');
            sb.Append(text);
        }

        // 生成中文确认详情；Content 超过 2000 字时完整保留前 2000 字并注明总长度。
        public string FormatDetail() {
            var sb = new StringBuilder();
            sb.Append("影响类别：").AppendLine(KindLabel());
            sb.Append("执行工具：").AppendLine(String.IsNullOrWhiteSpace(Tool) ? "（未指定）" : Tool.Trim());
            sb.Append("具体对象：").AppendLine(String.IsNullOrWhiteSpace(Target) ? "（未指定）" : Target.Trim());

            bool hasTitle = !String.IsNullOrWhiteSpace(WindowTitle);
            bool hasHandle = WindowHandle != 0;
            if (hasTitle || hasHandle) {
                sb.Append("目标窗口：");
                if (hasTitle && hasHandle) {
                    sb.Append(WindowTitle.Trim())
                      .Append(" (0x")
                      .Append(WindowHandle.ToString("X", CultureInfo.InvariantCulture))
                      .AppendLine(")");
                } else if (hasTitle) {
                    sb.AppendLine(WindowTitle.Trim());
                } else {
                    sb.Append("0x").AppendLine(WindowHandle.ToString("X", CultureInfo.InvariantCulture));
                }
            }

            if (!String.IsNullOrWhiteSpace(Amount)) {
                sb.Append("涉及金额：").AppendLine(Amount.Trim());
            }

            if (!String.IsNullOrEmpty(Content)) {
                sb.AppendLine("具体内容：");
                if (Content.Length > 2000) {
                    sb.Append(Content.Substring(0, 2000));
                    sb.Append("\n……（内容已截断，完整长度共 ")
                      .Append(Content.Length.ToString(CultureInfo.InvariantCulture))
                      .AppendLine(" 字）");
                } else {
                    sb.AppendLine(Content);
                }
            }

            return sb.ToString().TrimEnd();
        }
    }

    // 单次影响确认凭据：严格绑定首次批准时的动作签名，消耗一次后即失效。
    public sealed class ImpactApproval {
        public readonly string BindingSignature;
        public readonly ImpactKind Kind;
        public readonly string IntentKey;

        public bool Used { get; private set; }

        public ImpactApproval(ImpactAction action) {
            if (action == null) throw new ArgumentNullException("action");
            BindingSignature = action.Signature();
            Kind = action.Kind;
            IntentKey = String.IsNullOrWhiteSpace(action.IntentKey)
                ? AssistantPolicy.NormalizeIntentKey(action.Kind, action.Target, action.Content)
                : action.IntentKey.Trim();
            Used = false;
        }

        public bool Consume(ImpactAction action) {
            if (Used || action == null) return false;
            if (!String.Equals(action.Signature(), BindingSignature, StringComparison.Ordinal)) return false;
            Used = true;
            return true;
        }
    }

    public sealed class CommandSegment {
        public string Script;
        public CommandSafetyKind Safety;
        public ImpactKind Impact;
        public string Reason;
        public bool IsIndependent;
    }

    public sealed class CommandAnalysis {
        public CommandSafetyKind OverallSafety;
        public ImpactKind Impact;
        public string Reason;
        public List<CommandSegment> Segments = new List<CommandSegment>();
        public bool CanSplitAndRunSafePrefix;
    }

    public static class AssistantPolicy {
        // --- UI 四类实际影响词表 ---
        static readonly string[] PaymentCn = {
            "立即支付", "确认付款", "确认支付", "提交订单", "立即购买", "去结算",
            "付款", "支付", "下单", "转账", "购买", "结算", "充值", "打赏", "扣款", "缴费", "买单", "收银台"
        };
        static readonly string[] PaymentEn = {
            "confirm payment", "place order", "buy now", "pay now", "complete order",
            "checkout", "purchase", "payment", "transfer", "pay", "buy", "donate"
        };

        static readonly string[] DeleteCn = {
            "永久删除", "彻底删除", "清空回收站", "移除账号", "注销账号", "删除账号", "清除全部", "全部清除",
            "删除", "清空", "销毁", "格式化", "删掉"
        };
        static readonly string[] DeleteEn = {
            "remove permanently", "permanently delete", "empty trash", "empty recycle bin",
            "delete account", "remove account", "delete", "purge", "drop", "erase", "format", "destroy", "wipe"
        };

        static readonly string[] PublishCn = {
            "公开发布", "提交评论", "发表评论", "发布版本", "合并拉取请求",
            "发布", "发表", "投稿", "发帖", "推送"
        };
        static readonly string[] PublishEn = {
            "merge pull request", "create release", "submit review", "post comment", "submit comment",
            "publish", "post", "tweet", "push"
        };

        static readonly string[] SendCn = {
            "发送邮件", "发送消息", "发送文件", "提交表单", "分享给", "发邮件", "发消息",
            "发送", "群发", "转发", "上传", "寄送"
        };
        static readonly string[] SendEn = {
            "submit form", "send email", "send message", "send file",
            "send", "resend", "reply", "forward", "upload", "share", "email"
        };

        static readonly string[] MessagingWindowCn = {
            "微信", "企业微信", "钉钉", "飞书", "邮箱", "邮件", "腾讯qq"
        };
        static readonly string[] MessagingWindowEn = {
            "wechat", "qq", "dingtalk", "feishu", "lark", "teams", "slack",
            "outlook", "mail", "telegram", "discord", "gmail", "whatsapp", "thunderbird", "foxmail"
        };

        static readonly string[] ConfirmButtonCn = {
            "确认", "确定", "提交", "继续", "下一步", "同意并继续", "是"
        };
        static readonly string[] ConfirmButtonEn = {
            "confirm", "submit", "ok", "yes", "continue", "proceed"
        };

        static readonly string[] CancelButtonCn = {
            "取消", "关闭", "返回", "上一步", "否", "拒绝", "算了"
        };
        static readonly string[] CancelButtonEn = {
            "cancel", "close", "back", "no", "deny", "decline", "dismiss"
        };

        // --- UI 敏感系统/权限控件词表 ---
        static readonly string[] SensitiveUiCn = {
            "安装驱动", "关闭防护", "禁用防火墙", "安全设置", "系统设置", "恢复出厂", "管理员",
            "允许", "授权", "卸载", "重置", "授予", "信任", "权限", "安装"
        };
        static readonly string[] SensitiveUiEn = {
            "install driver", "run as administrator", "factory reset", "security settings",
            "allow", "grant", "uninstall", "reset", "install", "uac", "authorize",
            "permission", "administrator", "trust", "elevate"
        };

        static readonly string[] SecurityPromptWindowCn = {
            "用户帐户控制", "用户账户控制", "windows 安全中心", "安全警告"
        };
        static readonly string[] SecurityPromptWindowEn = {
            "user account control", "windows security", "security warning"
        };

        static readonly HashSet<string> VerifiableControlTypes = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "Button", "TabItem", "ListItem", "MenuItem", "Edit", "Hyperlink"
        };

        // --- 命令分析词表 ---
        static readonly HashSet<string> ControlFlowKeywords = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "if", "else", "elif", "elseif", "then", "fi", "for", "foreach", "while", "until",
            "do", "done", "switch", "case", "esac", "function", "try", "catch", "finally",
            "trap", "begin", "process", "end", "param", "filter", "class", "foreach-object"
        };

        static readonly HashSet<string> PipeInterpreters = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "sh", "bash", "zsh", "dash", "ksh", "powershell", "pwsh", "cmd",
            "iex", "invoke-expression", "python", "python3", "py", "node",
            "perl", "ruby", "php", "wscript", "cscript"
        };

        static readonly HashSet<string> ScriptExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            ".ps1", ".psm1", ".psd1", ".bat", ".cmd", ".sh", ".bash", ".zsh",
            ".vbs", ".vbe", ".js", ".jse", ".mjs", ".cjs", ".wsf", ".hta"
        };

        static readonly HashSet<string> ElevationDirectCommands = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "runas", "sc", "bcdedit", "diskpart", "netsh", "takeown", "msiexec",
            "set-service", "new-service", "stop-service", "start-service", "restart-service",
            "enable-windowsoptionalfeature", "disable-windowsoptionalfeature"
        };

        static readonly HashSet<string> DeleteCommands = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "remove-item", "rm", "del", "erase", "rd", "rmdir", "ri",
            "clear-recyclebin", "clear-content", "clc", "truncate", "shred"
        };

        static readonly HashSet<string> PsReadOnlyCommands = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "get-childitem", "gci", "dir", "ls",
            "get-location", "gl", "pwd",
            "get-content", "gc", "cat", "type",
            "select-string", "sls",
            "get-item", "gi",
            "test-path",
            "get-date",
            "write-output", "echo",
            "measure-object", "select-object", "sort-object", "where-object",
            "format-table", "format-list", "out-string",
            "get-process", "get-filehash",
            "resolve-path", "split-path", "join-path",
            "mkdir", "md",
            "findstr", "where"
        };

        static readonly HashSet<string> PosixReadOnlyCommands = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "ls", "pwd", "cat", "head", "tail", "wc", "grep", "rg",
            "which", "where", "whereis", "stat", "file",
            "basename", "dirname", "realpath", "readlink",
            "echo", "printf", "date", "uname",
            "cut", "tr", "diff", "mkdir", "findstr"
        };

        static readonly HashSet<string> GenericTargetWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            "", "command", "powershell", "pwsh", "bash", "sh", "cmd", "click", "type", "browse",
            "delete", "remove", "rm", "del", "send", "publish", "post", "push", "pay", "checkout",
            "confirm", "submit", "ok", "yes", "button",
            "删除", "永久删除", "彻底删除", "清空", "发送", "发布", "付款", "支付", "确认", "确定", "提交", "按钮"
        };

        static readonly Regex CurrencyRegex = new Regex(
            @"(?:[¥￥€£]\s*\d+|\$\s*\d+(?:\.\d+)?|\b(?:CNY|RMB|USD|EUR|GBP|JPY)\s*\d+|\d+(?:\.\d+)?\s*(?:元|块钱|CNY|RMB|USD|EUR|GBP))",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        static readonly Regex EmailRegex = new Regex(
            @"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}",
            RegexOptions.Compiled);

        static readonly Regex UrlRegex = new Regex(
            @"https?://[^\s'""<>()]+",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        static readonly Regex WinPathRegex = new Regex(
            @"[A-Za-z]:[\\/][^\s'""<>|;,)]+",
            RegexOptions.Compiled);

        static readonly Regex UnixRelPathRegex = new Regex(
            @"(?:\.{1,2}[\\/]|~[\\/]|/)[A-Za-z0-9._\-\u4e00-\u9fff\\/]+",
            RegexOptions.Compiled);

        static readonly Regex FileNameWithExtRegex = new Regex(
            @"[A-Za-z0-9_\-\u4e00-\u9fff]+\.[A-Za-z0-9]{1,8}",
            RegexOptions.Compiled);

        static readonly Regex PsAssignmentRegex = new Regex(
            @"^\$[A-Za-z_][A-Za-z0-9_:]*\s*(?:\+|-|\*|/|%)?=(?!=)",
            RegexOptions.Compiled);

        static readonly Regex BashAssignmentRegex = new Regex(
            @"^[A-Za-z_][A-Za-z0-9_]*=(?!=)",
            RegexOptions.Compiled);

        static readonly Regex DotNetDeleteRegex = new Regex(
            @"\[(?:System\.)?IO\.(?:File|Directory)\]\s*::\s*Delete\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        static readonly Regex DotNetDeleteArgRegex = new Regex(
            @"\[(?:System\.)?IO\.(?:File|Directory)\]\s*::\s*Delete\s*\(\s*['""]?([^'"",)\s]+)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        static readonly Regex Base64CallRegex = new Regex(
            @"\bFromBase64String\b",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static string ImpactLabel(ImpactKind kind) {
            switch (kind) {
                case ImpactKind.OutboundSend: return "外发消息/文件";
                case ImpactKind.PublicPublish: return "公开发布";
                case ImpactKind.PermanentDelete: return "永久删除";
                case ImpactKind.Payment: return "付款";
                default: return "普通操作";
            }
        }

        // 跨所有 UI 工具统一检测四类实际影响（优先级：Payment > PermanentDelete > PublicPublish > OutboundSend）。
        public static ImpactKind DetectUiImpact(string controlName, string windowTitle, string textValue, string tool) {
            string ctrl = (controlName ?? "").Trim();
            string win = (windowTitle ?? "").Trim();
            string text = textValue ?? "";
            string toolName = (tool ?? "").Trim();

            bool isCancel = !String.IsNullOrEmpty(ctrl) && MatchesAny(ctrl, CancelButtonCn, CancelButtonEn) &&
                            !MatchesAny(ctrl, PaymentCn, PaymentEn) &&
                            !MatchesAny(ctrl, DeleteCn, DeleteEn) &&
                            !MatchesAny(ctrl, PublishCn, PublishEn) &&
                            !MatchesAny(ctrl, SendCn, SendEn);
            if (isCancel) return ImpactKind.None;

            bool isConfirmBtn = !String.IsNullOrEmpty(ctrl) && MatchesAny(ctrl, ConfirmButtonCn, ConfirmButtonEn);
            bool isTypeTool = toolName.IndexOf("type", StringComparison.OrdinalIgnoreCase) >= 0;
            bool textHasNewline = text.IndexOf('\r') >= 0 || text.IndexOf('\n') >= 0;

            // 1. 付款（Payment）：控件名命中，或金额强提示，或付款窗口中的确认/提交/空白按钮。
            bool ctrlHasPayment = MatchesAny(ctrl, PaymentCn, PaymentEn);
            bool winHasPayment = MatchesAny(win, PaymentCn, PaymentEn);
            bool ctrlHasCurrency = HasCurrencyHint(ctrl);
            bool winHasCurrency = HasCurrencyHint(win);
            bool textHasCurrency = HasCurrencyHint(text);

            if (ctrlHasPayment) return ImpactKind.Payment;
            if (ctrlHasCurrency && (winHasPayment || isConfirmBtn || !isTypeTool)) return ImpactKind.Payment;
            if (winHasPayment && (String.IsNullOrEmpty(ctrl) || isConfirmBtn || ctrlHasCurrency || winHasCurrency || (isTypeTool && textHasNewline) || textHasCurrency)) {
                return ImpactKind.Payment;
            }

            // 2. 永久删除（PermanentDelete）：控件名命中，或删除/格式化确认弹窗中的确认按钮。
            if (MatchesAny(ctrl, DeleteCn, DeleteEn)) return ImpactKind.PermanentDelete;
            if (isConfirmBtn && MatchesAny(win, DeleteCn, DeleteEn)) return ImpactKind.PermanentDelete;

            // 3. 公开发布（PublicPublish）：控件名命中。
            if (MatchesAny(ctrl, PublishCn, PublishEn)) return ImpactKind.PublicPublish;

            // 4. 外发消息/文件（OutboundSend）：控件名命中，或在聊天/邮件/IM 窗口用 type 输入含回车内容。
            if (MatchesAny(ctrl, SendCn, SendEn)) return ImpactKind.OutboundSend;
            if (isTypeTool && textHasNewline && IsMessagingWindow(win)) return ImpactKind.OutboundSend;

            return ImpactKind.None;
        }

        // 判断点击在 ADMIN 模式下是否具备可核实的非敏感语义。
        public static bool IsVerifiableUiClick(string tool, string controlType, string controlName, bool isCoordinateClick, string windowTitle) {
            // 原始坐标点击无法核实控件语义，一律拒绝自动点击。
            if (isCoordinateClick) return false;
            if (String.IsNullOrWhiteSpace(controlName)) return false;
            if (String.IsNullOrWhiteSpace(controlType)) return false;

            string normalizedType = controlType.Trim();
            if (normalizedType.StartsWith("ControlType.", StringComparison.OrdinalIgnoreCase)) {
                normalizedType = normalizedType.Substring("ControlType.".Length);
            }
            if (!VerifiableControlTypes.Contains(normalizedType)) return false;

            // 触发任一四类实际影响必须走影响确认。
            if (DetectUiImpact(controlName, windowTitle, "", tool) != ImpactKind.None) return false;

            string ctrl = controlName.Trim();
            string win = (windowTitle ?? "").Trim();

            // 涉及安全/系统设置/卸载/权限/账户的按钮不可自动点击。
            if (MatchesAny(ctrl, SensitiveUiCn, SensitiveUiEn)) return false;
            if (MatchesAny(win, SecurityPromptWindowCn, SecurityPromptWindowEn) &&
                MatchesAny(ctrl, ConfirmButtonCn, ConfirmButtonEn)) {
                return false;
            }

            return true;
        }

        // 生成跨工具拒绝防绕过的规范意图键：kind:normalizedTarget（无法提取目标时退回到归一化摘要）。
        public static string NormalizeIntentKey(ImpactKind kind, string target, string content) {
            string prefix = kind.ToString() + ":";
            string extracted = ExtractCanonicalTarget(kind, target, content);
            if (!String.IsNullOrEmpty(extracted)) return prefix + extracted;

            string fallback = BuildFallbackSummary(target, content);
            return prefix + fallback;
        }

        // 检查候选动作是否试图通过换工具或泛化目标绕过用户已拒绝的同类影响动作。
        public static bool MatchesRejectedIntent(IEnumerable<string> rejectedIntents, ImpactAction candidate) {
            if (rejectedIntents == null || candidate == null || candidate.Kind == ImpactKind.None) return false;

            string kindPrefix = candidate.Kind.ToString() + ":";
            string candidateKey = String.IsNullOrWhiteSpace(candidate.IntentKey)
                ? NormalizeIntentKey(candidate.Kind, candidate.Target, candidate.Content)
                : candidate.IntentKey.Trim();
            string derivedKey = NormalizeIntentKey(candidate.Kind, candidate.Target, candidate.Content);

            string derivedBody = StripKindPrefix(derivedKey, kindPrefix);
            bool candidateGeneric = IsGenericIntentBody(derivedBody) && IsGenericIntentBody(CleanActionVerbs(candidate.Target ?? ""));

            var candidateDescriptors = CollectActionDescriptors(candidate, derivedBody);

            foreach (string raw in rejectedIntents) {
                if (String.IsNullOrWhiteSpace(raw)) continue;
                string rejected = raw.Trim();

                // 精确匹配规范意图键。
                if (String.Equals(rejected, candidateKey, StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(rejected, derivedKey, StringComparison.OrdinalIgnoreCase)) {
                    return true;
                }

                // 仅在同类实际影响之间检查绕过与对象重叠。
                if (!rejected.StartsWith(kindPrefix, StringComparison.OrdinalIgnoreCase)) continue;

                string rejectedBody = rejected.Substring(kindPrefix.Length).Trim();

                // 同类影响已被拒绝，且已拒绝项无特定目标或新动作目标为空/泛化，防止换工具绕过。
                if (String.IsNullOrEmpty(rejectedBody) || IsGenericIntentBody(rejectedBody) || candidateGeneric) {
                    return true;
                }

                var rejectedDescriptors = CollectTextDescriptors(rejectedBody);
                if (DescriptorsOverlap(rejectedBody, rejectedDescriptors, candidateDescriptors, candidate)) {
                    return true;
                }
            }

            return false;
        }

        // 结构化分析 PowerShell 或 Git Bash 命令；严禁按关键词放行未知脚本，支持混合脚本安全前缀拆分。
        public static CommandAnalysis AnalyzeCommand(string script, string shellKind) {
            var analysis = new CommandAnalysis();
            analysis.Segments = new List<CommandSegment>();

            if (String.IsNullOrWhiteSpace(script)) {
                analysis.OverallSafety = CommandSafetyKind.UnverifiableManual;
                analysis.Impact = ImpactKind.None;
                analysis.Reason = "命令为空，无法核实。";
                analysis.CanSplitAndRunSafePrefix = false;
                return analysis;
            }

            bool isBash = IsBashShell(shellKind);
            SplitResult split = SplitTopLevelStatements(script, isBash);

            if (split.HasUnclosedQuote) {
                var seg = new CommandSegment();
                seg.Script = script.Trim();
                seg.Safety = CommandSafetyKind.UnverifiableManual;
                seg.Impact = ImpactKind.None;
                seg.Reason = "命令存在未闭合引号，无法安全解析。";
                seg.IsIndependent = false;
                analysis.Segments.Add(seg);
                analysis.OverallSafety = CommandSafetyKind.UnverifiableManual;
                analysis.Impact = ImpactKind.None;
                analysis.Reason = seg.Reason;
                analysis.CanSplitAndRunSafePrefix = false;
                return analysis;
            }

            if (split.Statements.Count == 0) {
                analysis.OverallSafety = CommandSafetyKind.UnverifiableManual;
                analysis.Impact = ImpactKind.None;
                analysis.Reason = "命令仅包含空白或注释，无法核实。";
                analysis.CanSplitAndRunSafePrefix = false;
                return analysis;
            }

            // 脚本级耦合检测：存在 ||、控制流、here-doc、变量赋值或复杂子表达式时禁止安全前缀拆分。
            bool scriptHasCoupling = split.HasOrOperator || split.HasHereDoc || split.HasComplexSubExpression;
            var rawInfos = new List<SegmentAnalysisInternal>();

            for (int i = 0; i < split.Statements.Count; i++) {
                string stmt = split.Statements[i];
                SegmentAnalysisInternal info = AnalyzeSingleStatement(stmt, isBash);
                if (info.HasCoupling) scriptHasCoupling = true;
                rawInfos.Add(info);
            }

            CommandSafetyKind highestSafety = CommandSafetyKind.VerifiableNormal;
            ImpactKind highestImpact = ImpactKind.None;
            string primaryReason = "";

            for (int i = 0; i < rawInfos.Count; i++) {
                SegmentAnalysisInternal info = rawInfos[i];
                CommandSegment seg = info.Segment;
                seg.IsIndependent = !scriptHasCoupling && !info.HasCoupling;
                analysis.Segments.Add(seg);

                if ((int)seg.Safety > (int)highestSafety) {
                    highestSafety = seg.Safety;
                    primaryReason = seg.Reason;
                } else if (seg.Safety == highestSafety && String.IsNullOrEmpty(primaryReason) && !String.IsNullOrEmpty(seg.Reason)) {
                    primaryReason = seg.Reason;
                }

                if (ImpactPriority(seg.Impact) > ImpactPriority(highestImpact)) {
                    highestImpact = seg.Impact;
                }
            }

            analysis.OverallSafety = highestSafety;
            analysis.Impact = highestImpact;
            analysis.Reason = String.IsNullOrEmpty(primaryReason)
                ? (highestSafety == CommandSafetyKind.VerifiableNormal ? "全部命令段均在可核实白名单内。" : "存在需人工确认或核实的命令段。")
                : primaryReason;

            // 混合脚本安全前缀拆分判定：
            // 至少 2 段，整个脚本无控制流/变量耦合，存在至少 1 个前导可验证独立段，且后续存在非 VerifiableNormal 段。
            int firstNonSafe = -1;
            for (int i = 0; i < analysis.Segments.Count; i++) {
                if (analysis.Segments[i].Safety != CommandSafetyKind.VerifiableNormal) {
                    firstNonSafe = i;
                    break;
                }
            }

            bool canSplit = false;
            if (!scriptHasCoupling && analysis.Segments.Count > 1 && firstNonSafe >= 1) {
                canSplit = true;
                for (int i = 0; i < firstNonSafe; i++) {
                    if (analysis.Segments[i].Safety != CommandSafetyKind.VerifiableNormal || !analysis.Segments[i].IsIndependent) {
                        canSplit = false;
                        break;
                    }
                }
            }
            analysis.CanSplitAndRunSafePrefix = canSplit;
            return analysis;
        }

        // ==================== 词法切分与单段结构分析 ====================

        sealed class SplitResult {
            public List<string> Statements = new List<string>();
            public bool HasUnclosedQuote;
            public bool HasOrOperator;
            public bool HasHereDoc;
            public bool HasComplexSubExpression;
        }

        sealed class Token {
            public string Raw;
            public string Value;
            public bool WasQuoted;
            public bool SingleQuoted;
            public bool IsOperator;
        }

        sealed class PipelineStage {
            public List<Token> Tokens = new List<Token>();
            public bool HasWriteRedirection;
            public string RedirectionDetail;
        }

        sealed class SegmentAnalysisInternal {
            public CommandSegment Segment;
            public bool HasCoupling;
        }

        static bool IsBashShell(string shellKind) {
            if (String.IsNullOrWhiteSpace(shellKind)) return false;
            string s = shellKind.Trim().ToLowerInvariant();
            return s.IndexOf("bash", StringComparison.Ordinal) >= 0 || s == "sh" || s == "zsh" || s == "gitbash";
        }

        // 引号感知顶层语句切分器：按 ;、&&、\n 拆分顶层语句，识别 ||、here-doc 与复杂子表达式。
        static SplitResult SplitTopLevelStatements(string script, bool isBash) {
            var res = new SplitResult();
            var current = new StringBuilder();
            bool inSingle = false;
            bool inDouble = false;
            int parenDepth = 0;
            int braceDepth = 0;
            int bracketDepth = 0;

            int len = script.Length;
            for (int i = 0; i < len; i++) {
                char c = script[i];
                char next = i + 1 < len ? script[i + 1] : '\0';

                // PowerShell here-string (@' / @") 检测（引号外）
                if (!inSingle && !inDouble && c == '@' && (next == '\'' || next == '"')) {
                    res.HasHereDoc = true;
                }

                // Bash here-doc / here-string (<< / <<<) 检测（引号外）
                if (!inSingle && !inDouble && c == '<' && next == '<') {
                    res.HasHereDoc = true;
                }

                // 子壳 $(...) 检测（单引号外均会执行）
                if (!inSingle && c == '$' && next == '(') {
                    res.HasComplexSubExpression = true;
                }

                // 单引号处理
                if (inSingle) {
                    current.Append(c);
                    if (c == '\'') {
                        if (!isBash && next == '\'') {
                            current.Append(next);
                            i++;
                        } else {
                            inSingle = false;
                        }
                    }
                    continue;
                }

                // 双引号处理
                if (inDouble) {
                    current.Append(c);
                    if (isBash && c == '\\' && i + 1 < len) {
                        current.Append(next);
                        i++;
                    } else if (!isBash && c == '`' && i + 1 < len) {
                        current.Append(next);
                        i++;
                    } else if (c == '"') {
                        inDouble = false;
                    }
                    continue;
                }

                // 引号外转义（仅 Bash 反斜杠转义）
                if (isBash && c == '\\' && i + 1 < len) {
                    if (next == '\n') {
                        i++;
                        current.Append(' ');
                        continue;
                    }
                    if (next == '\r' && i + 2 < len && script[i + 2] == '\n') {
                        i += 2;
                        current.Append(' ');
                        continue;
                    }
                    current.Append(c);
                    current.Append(next);
                    i++;
                    continue;
                }

                if (c == '\'') {
                    inSingle = true;
                    current.Append(c);
                    continue;
                }
                if (c == '"') {
                    inDouble = true;
                    current.Append(c);
                    continue;
                }

                // 注释处理：行首或空白/分隔符后的 #
                if (c == '#' && (current.Length == 0 || char.IsWhiteSpace(current[current.Length - 1]))) {
                    while (i < len && script[i] != '\n') i++;
                    if (parenDepth == 0 && braceDepth == 0 && bracketDepth == 0) {
                        FlushStatement(res.Statements, current);
                    }
                    continue;
                }

                // 括号嵌套层级
                if (c == '(') { parenDepth++; current.Append(c); continue; }
                if (c == ')' && parenDepth > 0) { parenDepth--; current.Append(c); continue; }
                if (c == '{') { braceDepth++; current.Append(c); continue; }
                if (c == '}' && braceDepth > 0) { braceDepth--; current.Append(c); continue; }
                if (c == '[') { bracketDepth++; current.Append(c); continue; }
                if (c == ']' && bracketDepth > 0) { bracketDepth--; current.Append(c); continue; }

                bool atTop = parenDepth == 0 && braceDepth == 0 && bracketDepth == 0;

                if (atTop) {
                    // || 依赖前序失败状态，标记不可拆分，但仍保留切分以全面检查每段风险。
                    if (c == '|' && next == '|') {
                        res.HasOrOperator = true;
                        FlushStatement(res.Statements, current);
                        i++;
                        continue;
                    }
                    if (c == '&' && next == '&') {
                        FlushStatement(res.Statements, current);
                        i++;
                        continue;
                    }
                    if (c == ';' || c == '\n') {
                        FlushStatement(res.Statements, current);
                        continue;
                    }
                    if (c == '\r') {
                        if (next == '\n') i++;
                        FlushStatement(res.Statements, current);
                        continue;
                    }
                }

                current.Append(c);
            }

            if (inSingle || inDouble || parenDepth != 0 || braceDepth != 0 || bracketDepth != 0) {
                if (inSingle || inDouble) res.HasUnclosedQuote = true;
                else res.HasComplexSubExpression = true;
            }

            FlushStatement(res.Statements, current);
            return res;
        }

        static void FlushStatement(List<string> statements, StringBuilder current) {
            string text = current.ToString().Trim();
            current.Length = 0;
            if (!String.IsNullOrEmpty(text)) statements.Add(text);
        }

        static SegmentAnalysisInternal AnalyzeSingleStatement(string stmt, bool isBash) {
            var info = new SegmentAnalysisInternal();
            var seg = new CommandSegment();
            seg.Script = stmt;
            seg.Safety = CommandSafetyKind.UnverifiableManual;
            seg.Impact = ImpactKind.None;
            info.Segment = seg;

            // 检测单段内耦合特征（变量赋值、控制流关键字、here-doc、复杂子表达式）
            List<Token> tokens = TokenizeStatement(stmt, isBash);
            if (tokens.Count == 0) {
                seg.Reason = "空命令段，无法核实。";
                return info;
            }

            bool hasControlFlow = ContainsControlFlow(tokens);
            bool hasVarAssign = IsVariableAssignment(stmt, tokens);
            bool hasHereDoc = ContainsHereDocOutsideSingleQuotes(stmt);
            bool hasSubshell = ContainsSubshellOutsideSingleQuotes(stmt);
            bool hasBacktick = ContainsBacktickOutsideSingleQuotes(stmt);

            if (hasControlFlow || hasVarAssign || hasHereDoc || hasSubshell) {
                info.HasCoupling = true;
            }

            List<PipelineStage> stages = BuildPipelineStages(tokens);

            // 预检测各阶段四类影响与提权（即使最终判为不可核实，也便于保留清晰原因）
            string obfuscationReason = DetectObfuscationOrDynamicExecution(stmt, tokens, stages, hasBacktick, hasSubshell, hasHereDoc);
            string elevationReason = DetectElevation(stmt, tokens, stages);
            ImpactKind detectedImpact;
            string impactReason = DetectCommandImpact(stmt, tokens, stages, out detectedImpact);

            // (a) 混淆 / 动态执行 / 不可核实（绝不自动放行）
            if (!String.IsNullOrEmpty(obfuscationReason)) {
                seg.Safety = CommandSafetyKind.UnverifiableManual;
                seg.Impact = detectedImpact;
                seg.Reason = obfuscationReason;
                return info;
            }

            // (b) Windows 提权检测
            if (!String.IsNullOrEmpty(elevationReason)) {
                seg.Safety = CommandSafetyKind.RequiresElevation;
                seg.Impact = detectedImpact;
                seg.Reason = elevationReason;
                return info;
            }

            // (c) 四类实际影响检测
            if (detectedImpact != ImpactKind.None) {
                seg.Safety = CommandSafetyKind.RequiresImpactConfirm;
                seg.Impact = detectedImpact;
                seg.Reason = impactReason;
                return info;
            }

            // 控制流 / 变量赋值 / 块语句不能进入只读白名单
            if (hasControlFlow) {
                seg.Safety = CommandSafetyKind.UnverifiableManual;
                seg.Reason = "包含流程控制语句，无法静态核实全部执行路径。";
                return info;
            }
            if (hasVarAssign) {
                seg.Safety = CommandSafetyKind.UnverifiableManual;
                seg.Reason = "包含变量或环境赋值，可能影响后续命令行为。";
                return info;
            }

            // (d) 严格白名单的可验证普通命令检查
            string rejectReason;
            if (IsStrictlyVerifiableNormal(stages, isBash, out rejectReason)) {
                seg.Safety = CommandSafetyKind.VerifiableNormal;
                seg.Impact = ImpactKind.None;
                seg.Reason = "属于可核实的只读、版本查询或本地独立编译命令。";
                return info;
            }

            seg.Safety = CommandSafetyKind.UnverifiableManual;
            seg.Impact = ImpactKind.None;
            seg.Reason = String.IsNullOrEmpty(rejectReason) ? "不在可核实白名单内，需由用户手动核实。" : rejectReason;
            return info;
        }

        // 引号感知词法分词，分离管道符 | 与重定向符号。
        static List<Token> TokenizeStatement(string stmt, bool isBash) {
            var tokens = new List<Token>();
            int i = 0;
            int len = stmt.Length;

            while (i < len) {
                while (i < len && char.IsWhiteSpace(stmt[i])) i++;
                if (i >= len) break;

                // 单独的管道符 | 或 |&
                if (stmt[i] == '|') {
                    string op = (i + 1 < len && stmt[i + 1] == '&') ? "|&" : "|";
                    tokens.Add(new Token { Raw = op, Value = op, IsOperator = true });
                    i += op.Length;
                    continue;
                }

                // 独立括号块 { ... } 作为整体 token 保留，便于检测脚本块内部动作。
                if (stmt[i] == '{') {
                    int start = i;
                    int depth = 0;
                    bool inS = false;
                    bool inD = false;
                    while (i < len) {
                        char ch = stmt[i];
                        if (inS) {
                            if (ch == '\'') inS = false;
                        } else if (inD) {
                            if (isBash && ch == '\\' && i + 1 < len) i++;
                            else if (!isBash && ch == '`' && i + 1 < len) i++;
                            else if (ch == '"') inD = false;
                        } else {
                            if (ch == '\'') inS = true;
                            else if (ch == '"') inD = true;
                            else if (ch == '{') depth++;
                            else if (ch == '}') {
                                depth--;
                                if (depth == 0) { i++; break; }
                            }
                        }
                        i++;
                    }
                    string block = stmt.Substring(start, i - start);
                    tokens.Add(new Token { Raw = block, Value = block });
                    continue;
                }

                // 普通参数 / 带引号参数 / 重定向符号
                var raw = new StringBuilder();
                var val = new StringBuilder();
                bool quoted = false;
                bool singleOnly = true;
                bool anyChar = false;

                while (i < len && !char.IsWhiteSpace(stmt[i]) && stmt[i] != '|') {
                    char ch = stmt[i];
                    if (ch == '\'') {
                        quoted = true;
                        raw.Append(ch);
                        i++;
                        while (i < len) {
                            if (stmt[i] == '\'') {
                                if (!isBash && i + 1 < len && stmt[i + 1] == '\'') {
                                    raw.Append("''");
                                    val.Append('\'');
                                    i += 2;
                                    continue;
                                }
                                raw.Append('\'');
                                i++;
                                break;
                            }
                            raw.Append(stmt[i]);
                            val.Append(stmt[i]);
                            i++;
                        }
                        anyChar = true;
                        continue;
                    }
                    if (ch == '"') {
                        quoted = true;
                        singleOnly = false;
                        raw.Append(ch);
                        i++;
                        while (i < len) {
                            char qc = stmt[i];
                            if (isBash && qc == '\\' && i + 1 < len) {
                                raw.Append(qc);
                                raw.Append(stmt[i + 1]);
                                val.Append(stmt[i + 1]);
                                i += 2;
                                continue;
                            }
                            if (!isBash && qc == '`' && i + 1 < len) {
                                raw.Append(qc);
                                raw.Append(stmt[i + 1]);
                                val.Append(stmt[i + 1]);
                                i += 2;
                                continue;
                            }
                            if (qc == '"') {
                                raw.Append('"');
                                i++;
                                break;
                            }
                            raw.Append(qc);
                            val.Append(qc);
                            i++;
                        }
                        anyChar = true;
                        continue;
                    }
                    if (isBash && ch == '\\' && i + 1 < len) {
                        singleOnly = false;
                        raw.Append(ch);
                        raw.Append(stmt[i + 1]);
                        val.Append(stmt[i + 1]);
                        i += 2;
                        anyChar = true;
                        continue;
                    }
                    singleOnly = false;
                    raw.Append(ch);
                    val.Append(ch);
                    i++;
                    anyChar = true;
                }

                if (anyChar) {
                    tokens.Add(new Token {
                        Raw = raw.ToString(),
                        Value = val.ToString(),
                        WasQuoted = quoted,
                        SingleQuoted = quoted && singleOnly
                    });
                }
            }

            return tokens;
        }

        // 将 token 序列按管道符拆成阶段，并识别每个阶段中的输出重定向。
        static List<PipelineStage> BuildPipelineStages(List<Token> tokens) {
            var stages = new List<PipelineStage>();
            var current = new PipelineStage();

            for (int i = 0; i < tokens.Count; i++) {
                Token tk = tokens[i];
                if (tk.IsOperator && (tk.Value == "|" || tk.Value == "|&")) {
                    stages.Add(current);
                    current = new PipelineStage();
                    continue;
                }

                if (!tk.WasQuoted && IsRedirectionToken(tk.Value)) {
                    string redir = tk.Value;
                    string target = ExtractInlineRedirTarget(redir);
                    bool consumedNext = false;
                    if (String.IsNullOrEmpty(target) && !IsSelfContainedSafeRedir(redir) && i + 1 < tokens.Count && !tokens[i + 1].IsOperator) {
                        target = tokens[i + 1].Value;
                        consumedNext = true;
                    }

                    if (!IsSafeRedirection(redir, target)) {
                        current.HasWriteRedirection = true;
                        current.RedirectionDetail = redir + (String.IsNullOrEmpty(target) ? "" : " " + target);
                    }

                    if (consumedNext) i++;
                    continue;
                }

                current.Tokens.Add(tk);
            }

            stages.Add(current);
            return stages;
        }

        static bool IsRedirectionToken(string value) {
            if (String.IsNullOrEmpty(value)) return false;
            if (value == ">" || value == ">>" || value == "&>" || value == "&>>" || value == "*>" || value == "*>>") return true;
            if (Regex.IsMatch(value, @"^(?:[1-6\*&])?>>?(?:&\d+|.*)?$")) {
                // 排除单纯以 > 开头但属于比较符的情况（PS 比较用 -gt，Bash 重定向用 >）
                return value.IndexOf('>') >= 0;
            }
            return false;
        }

        static bool IsSelfContainedSafeRedir(string redir) {
            string s = redir.Trim();
            return s == "2>&1" || s == "1>&2" || s == "*>&1";
        }

        static string ExtractInlineRedirTarget(string redir) {
            int idx = redir.LastIndexOf('>');
            if (idx < 0 || idx + 1 >= redir.Length) return "";
            string rest = redir.Substring(idx + 1).Trim();
            if (rest.StartsWith("&", StringComparison.Ordinal)) return "";
            return rest;
        }

        // 仅放行 2>&1 / 1>&2 或指向 /dev/null、$null、NUL 的无副作用重定向。
        static bool IsSafeRedirection(string redir, string target) {
            if (IsSelfContainedSafeRedir(redir)) return true;
            string t = (target ?? "").Trim().Trim('\'', '"');
            if (String.Equals(t, "/dev/null", StringComparison.OrdinalIgnoreCase)) return true;
            if (String.Equals(t, "$null", StringComparison.OrdinalIgnoreCase)) return true;
            if (String.Equals(t, "nul", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        static bool ContainsControlFlow(List<Token> tokens) {
            for (int i = 0; i < tokens.Count; i++) {
                Token tk = tokens[i];
                if (tk.WasQuoted || tk.IsOperator) continue;
                string v = tk.Value;
                if (v.StartsWith("{", StringComparison.Ordinal)) continue;
                // 仅在语句起始、管道起始或独立关键字位置判断流程控制
                if (i == 0 || tokens[i - 1].IsOperator) {
                    string baseCmd = NormalizeCommandName(v);
                    if (ControlFlowKeywords.Contains(baseCmd) || baseCmd == "%") return true;
                }
                if (v.Equals("then", StringComparison.OrdinalIgnoreCase) ||
                    v.Equals("fi", StringComparison.OrdinalIgnoreCase) ||
                    v.Equals("elif", StringComparison.OrdinalIgnoreCase) ||
                    v.Equals("elseif", StringComparison.OrdinalIgnoreCase) ||
                    v.Equals("done", StringComparison.OrdinalIgnoreCase) ||
                    v.Equals("esac", StringComparison.OrdinalIgnoreCase) ||
                    v.Equals("catch", StringComparison.OrdinalIgnoreCase) ||
                    v.Equals("finally", StringComparison.OrdinalIgnoreCase)) {
                    return true;
                }
            }
            return false;
        }

        static bool IsVariableAssignment(string stmt, List<Token> tokens) {
            string trimmed = stmt.TrimStart();
            if (PsAssignmentRegex.IsMatch(trimmed)) return true;
            if (BashAssignmentRegex.IsMatch(trimmed)) return true;
            if (tokens.Count > 0 && !tokens[0].WasQuoted) {
                string cmd = NormalizeCommandName(tokens[0].Value);
                if (cmd == "set-variable" || cmd == "sv" || cmd == "new-variable" || cmd == "nv" ||
                    cmd == "export" || cmd == "declare" || cmd == "local" || cmd == "typeset" || cmd == "readonly") {
                    return true;
                }
            }
            return false;
        }

        static bool ContainsHereDocOutsideSingleQuotes(string stmt) {
            bool inSingle = false;
            bool inDouble = false;
            for (int i = 0; i < stmt.Length; i++) {
                char c = stmt[i];
                char next = i + 1 < stmt.Length ? stmt[i + 1] : '\0';
                if (inSingle) {
                    if (c == '\'') inSingle = false;
                    continue;
                }
                if (inDouble) {
                    if (c == '"') inDouble = false;
                    continue;
                }
                if (c == '\'') { inSingle = true; continue; }
                if (c == '"') { inDouble = true; continue; }
                if (c == '<' && next == '<') return true;
                if (c == '@' && (next == '\'' || next == '"')) return true;
            }
            return false;
        }

        static bool ContainsSubshellOutsideSingleQuotes(string stmt) {
            bool inSingle = false;
            for (int i = 0; i < stmt.Length; i++) {
                char c = stmt[i];
                char next = i + 1 < stmt.Length ? stmt[i + 1] : '\0';
                if (inSingle) {
                    if (c == '\'') inSingle = false;
                    continue;
                }
                if (c == '\'') { inSingle = true; continue; }
                if (c == '$' && next == '(') return true;
            }
            return false;
        }

        static bool ContainsBacktickOutsideSingleQuotes(string stmt) {
            bool inSingle = false;
            for (int i = 0; i < stmt.Length; i++) {
                char c = stmt[i];
                if (inSingle) {
                    if (c == '\'') inSingle = false;
                    continue;
                }
                if (c == '\'') { inSingle = true; continue; }
                if (c == '`') return true;
            }
            return false;
        }

        // (a) 检测混淆、动态执行、编码载荷、管道解释器与未知外部脚本。
        static string DetectObfuscationOrDynamicExecution(
            string stmt,
            List<Token> tokens,
            List<PipelineStage> stages,
            bool hasBacktick,
            bool hasSubshell,
            bool hasHereDoc) {

            if (hasBacktick) return "包含反引号命令替换或混淆转义，无法自动核实。";
            if (hasSubshell) return "包含 $() 子壳或子表达式动态求值，无法自动核实。";
            if (hasHereDoc) return "包含 here-doc/here-string 多行载荷，无法自动核实。";
            if (Base64CallRegex.IsMatch(stmt)) return "包含 Base64 动态解码调用（FromBase64String），无法自动核实。";

            for (int s = 0; s < stages.Count; s++) {
                PipelineStage stage = stages[s];
                if (stage.Tokens.Count == 0) continue;

                string rawCmd = stage.Tokens[0].Value;
                string cmd = NormalizeCommandName(rawCmd);

                // 管道送给解释器：| sh, | bash, | powershell, | pwsh, | iex, | python, | node 等
                if (s > 0 && PipeInterpreters.Contains(cmd)) {
                    return "将管道输出直接送入解释器（| " + rawCmd + "），无法自动核实。";
                }

                // 明确动态执行指令
                if (cmd == "invoke-expression" || cmd == "iex" || cmd == "eval") {
                    return "包含动态代码执行指令（" + rawCmd + "），无法自动核实。";
                }

                // source / . 执行外部脚本，或 & 调用动态表达式/脚本
                if (cmd == "source" || rawCmd == ".") {
                    return "包含外部脚本加载执行（" + rawCmd + "），无法自动核实。";
                }
                if (rawCmd == "&") {
                    if (stage.Tokens.Count < 2) return "包含动态调用操作符 &，无法自动核实。";
                    string invoked = stage.Tokens[1].Value;
                    string invokedCmd = NormalizeCommandName(invoked);
                    if (invoked.StartsWith("$", StringComparison.Ordinal) ||
                        invoked.StartsWith("{", StringComparison.Ordinal) ||
                        invoked.StartsWith("(", StringComparison.Ordinal) ||
                        HasScriptExtension(invoked) ||
                        invokedCmd != "csc") {
                        return "包含调用操作符 & 执行动态或外部命令，无法自动核实。";
                    }
                }

                // 检测 -EncodedCommand / -enc / -ec
                for (int k = 1; k < stage.Tokens.Count; k++) {
                    string arg = stage.Tokens[k].Value;
                    if (arg.Equals("-EncodedCommand", StringComparison.OrdinalIgnoreCase) ||
                        arg.Equals("-enc", StringComparison.OrdinalIgnoreCase) ||
                        arg.Equals("-ec", StringComparison.OrdinalIgnoreCase) ||
                        arg.Equals("-e", StringComparison.OrdinalIgnoreCase) && (cmd == "powershell" || cmd == "pwsh")) {
                        return "包含编码命令参数（" + arg + "），无法自动核实。";
                    }
                }

                // 调用脚本解释器执行内联未知代码
                if (cmd == "python" || cmd == "python3" || cmd == "py") {
                    if (HasAnyArg(stage.Tokens, 1, "-c")) {
                        return "调用 Python 执行内联代码（-c），无法自动核实。";
                    }
                    if (HasScriptFileArgument(stage.Tokens, 1, ".py")) {
                        return "调用 Python 执行本地未知脚本文件，无法自动核实。";
                    }
                }
                if (cmd == "node") {
                    if (HasAnyArg(stage.Tokens, 1, "-e", "--eval", "-p", "--print")) {
                        return "调用 Node.js 执行内联代码，无法自动核实。";
                    }
                    if (HasScriptFileArgument(stage.Tokens, 1, ".js", ".mjs", ".cjs")) {
                        return "调用 Node.js 执行未知脚本文件，无法自动核实。";
                    }
                }
                if (cmd == "powershell" || cmd == "pwsh") {
                    if (HasAnyArg(stage.Tokens, 1, "-c", "-command", "-f", "-file")) {
                        return "嵌套调用 PowerShell 执行内联命令或脚本文件，无法自动核实。";
                    }
                    if (HasAnyScriptExtensionArg(stage.Tokens, 1)) {
                        return "调用 PowerShell 执行外部脚本文件，无法自动核实。";
                    }
                }
                if (cmd == "cmd") {
                    if (HasAnyArg(stage.Tokens, 1, "/c", "/k", "-c")) {
                        return "调用 cmd 执行内联命令（/c），无法自动核实。";
                    }
                }
                if (cmd == "bash" || cmd == "sh" || cmd == "zsh" || cmd == "dash") {
                    if (HasAnyArg(stage.Tokens, 1, "-c")) {
                        return "调用 Shell 执行内联命令（-c），无法自动核实。";
                    }
                    if (stage.Tokens.Count > 1 && !stage.Tokens[1].Value.StartsWith("-", StringComparison.Ordinal)) {
                        return "调用 Shell 执行外部脚本文件，无法自动核实。";
                    }
                }
                if ((cmd == "perl" || cmd == "ruby") && HasAnyArg(stage.Tokens, 1, "-e")) {
                    return "调用脚本解释器执行内联代码，无法自动核实。";
                }
                if (cmd == "wscript" || cmd == "cscript" || cmd == "mshta") {
                    return "调用系统脚本宿主（" + rawCmd + "），无法自动核实。";
                }

                // 直接执行本地或远程未知脚本文件（.ps1/.bat/.cmd/.sh/.vbs/.js 等）
                if (HasScriptExtension(rawCmd)) {
                    return "执行外部脚本文件（" + rawCmd + "），无法自动核实。";
                }

                // 检测脚本块内嵌混淆/动态执行（如 Where-Object { iex ... }）
                for (int k = 1; k < stage.Tokens.Count; k++) {
                    string val = stage.Tokens[k].Value;
                    if (val.StartsWith("{", StringComparison.Ordinal) && val.EndsWith("}", StringComparison.Ordinal)) {
                        string inner = val.Substring(1, val.Length - 2);
                        if (ContainsWord(inner, "iex") || ContainsWord(inner, "invoke-expression") ||
                            ContainsWord(inner, "eval") || Base64CallRegex.IsMatch(inner)) {
                            return "脚本块内部包含动态执行指令，无法自动核实。";
                        }
                    }
                }
            }

            return null;
        }

        // (b) 检测需要 Windows 提权或系统级管理权限的操作。
        static string DetectElevation(string stmt, List<Token> tokens, List<PipelineStage> stages) {
            for (int s = 0; s < stages.Count; s++) {
                PipelineStage stage = stages[s];
                if (stage.Tokens.Count == 0) continue;

                string rawCmd = stage.Tokens[0].Value;
                string cmd = NormalizeCommandName(rawCmd);

                // Start-Process 含 -Verb RunAs
                if (cmd == "start-process" || cmd == "saps" || cmd == "start") {
                    for (int k = 1; k < stage.Tokens.Count; k++) {
                        string arg = stage.Tokens[k].Value;
                        if (arg.Equals("-Verb", StringComparison.OrdinalIgnoreCase) &&
                            k + 1 < stage.Tokens.Count &&
                            stage.Tokens[k + 1].Value.Equals("RunAs", StringComparison.OrdinalIgnoreCase)) {
                            return "包含 Start-Process -Verb RunAs 提权请求，需要管理员权限。";
                        }
                        if (arg.Equals("-Verb:RunAs", StringComparison.OrdinalIgnoreCase)) {
                            return "包含 Start-Process -Verb RunAs 提权请求，需要管理员权限。";
                        }
                    }
                }

                // 直接提权/服务/系统管理命令
                if (ElevationDirectCommands.Contains(cmd)) {
                    // sc / sc.exe 仅在带参数或显式 sc.exe 时触发提权提示
                    if (cmd == "sc" && stage.Tokens.Count == 1 && !rawCmd.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) {
                        continue;
                    }
                    return "包含系统管理或服务控制命令（" + rawCmd + "），需要 Windows 管理员权限。";
                }

                // net start / net stop / net user / net localgroup
                if (cmd == "net" && stage.Tokens.Count > 1) {
                    string sub = stage.Tokens[1].Value.ToLowerInvariant();
                    if (sub == "start" || sub == "stop" || sub == "user" || sub == "localgroup") {
                        return "包含系统服务或账户管理命令（net " + sub + "），需要管理员权限。";
                    }
                }

                // reg add / reg delete 指向 HKLM 或 HKEY_LOCAL_MACHINE
                if (cmd == "reg" && stage.Tokens.Count > 2) {
                    string sub = stage.Tokens[1].Value.ToLowerInvariant();
                    if (sub == "add" || sub == "delete") {
                        for (int k = 2; k < stage.Tokens.Count; k++) {
                            string arg = stage.Tokens[k].Value;
                            if (arg.StartsWith("HKLM", StringComparison.OrdinalIgnoreCase) ||
                                arg.StartsWith("HKEY_LOCAL_MACHINE", StringComparison.OrdinalIgnoreCase)) {
                                return "修改系统级注册表（reg " + sub + " " + arg + "），需要管理员权限。";
                            }
                        }
                    }
                }

                // icacls 指向系统目录
                if (cmd == "icacls") {
                    for (int k = 1; k < stage.Tokens.Count; k++) {
                        if (IsSystemDirectoryPath(stage.Tokens[k].Value)) {
                            return "修改系统目录权限（icacls " + stage.Tokens[k].Value + "），需要管理员权限。";
                        }
                    }
                }

                // winget install / choco install
                if ((cmd == "winget" || cmd == "choco") && stage.Tokens.Count > 1 &&
                    stage.Tokens[1].Value.Equals("install", StringComparison.OrdinalIgnoreCase)) {
                    return "安装系统软件包（" + rawCmd + " install），可能需要管理员权限。";
                }
            }

            // 脚本块内嵌套提权调用（例如 if (...) { sc.exe stop ... }）
            if (Regex.IsMatch(stmt, @"\bStart-Process\b[^\r\n;]*-Verb\s+RunAs\b", RegexOptions.IgnoreCase) ||
                Regex.IsMatch(stmt, @"\b(?:bcdedit|diskpart|runas|msiexec|Enable-WindowsOptionalFeature|Disable-WindowsOptionalFeature)\b", RegexOptions.IgnoreCase)) {
                return "命令内部包含提权或系统级管理调用，需要 Windows 管理员权限。";
            }

            return null;
        }

        // (c) 检测命令中的四类实际影响（Payment > PermanentDelete > PublicPublish > OutboundSend）。
        static string DetectCommandImpact(string stmt, List<Token> tokens, List<PipelineStage> stages, out ImpactKind impact) {
            impact = ImpactKind.None;
            string reason = null;

            // 先检查 .NET 文件/目录永久删除静态调用
            if (DotNetDeleteRegex.IsMatch(stmt)) {
                impact = ImpactKind.PermanentDelete;
                reason = "调用 .NET File/Directory.Delete 执行永久删除。";
            }

            for (int s = 0; s < stages.Count; s++) {
                PipelineStage stage = stages[s];
                if (stage.Tokens.Count == 0) continue;

                string rawCmd = stage.Tokens[0].Value;
                string cmd = NormalizeCommandName(rawCmd);
                ImpactKind stageImpact = ImpactKind.None;
                string stageReason = null;

                // 1. Payment（最高优先级）：支付/扣款 API 或付款写请求
                if (IsPaymentCommand(cmd, stage.Tokens, stmt)) {
                    stageImpact = ImpactKind.Payment;
                    stageReason = "命令涉及支付或扣款接口写请求，需要付款确认。";
                }
                // 2. PermanentDelete
                else if (DeleteCommands.Contains(cmd)) {
                    stageImpact = ImpactKind.PermanentDelete;
                    stageReason = "包含永久删除或清空命令（" + rawCmd + "）。";
                } else if (cmd == "find" && HasAnyArg(stage.Tokens, 1, "-delete")) {
                    stageImpact = ImpactKind.PermanentDelete;
                    stageReason = "包含 find -delete 永久删除操作。";
                } else if (cmd == "git") {
                    string gitSub;
                    int gitSubIdx = FindGitSubcommand(stage.Tokens, out gitSub);
                    if (gitSub == "clean") {
                        stageImpact = ImpactKind.PermanentDelete;
                        stageReason = "包含 git clean 永久清理未跟踪文件操作。";
                    } else if (gitSub == "reset" && HasAnyArg(stage.Tokens, gitSubIdx + 1, "--hard")) {
                        stageImpact = ImpactKind.PermanentDelete;
                        stageReason = "包含 git reset --hard 丢弃本地修改操作。";
                    } else if (gitSub == "branch" && HasExactCaseArg(stage.Tokens, gitSubIdx + 1, "-D")) {
                        stageImpact = ImpactKind.PermanentDelete;
                        stageReason = "包含 git branch -D 强制删除分支操作。";
                    } else if (gitSub == "push") {
                        stageImpact = ImpactKind.PublicPublish;
                        stageReason = "包含 git push 向远端仓库推送提交。";
                    }
                }
                // 3. PublicPublish
                else if ((cmd == "npm" || cmd == "yarn" || cmd == "pnpm" || cmd == "cargo") &&
                         stage.Tokens.Count > 1 && stage.Tokens[1].Value.Equals("publish", StringComparison.OrdinalIgnoreCase)) {
                    stageImpact = ImpactKind.PublicPublish;
                    stageReason = "包含公开发布包命令（" + rawCmd + " publish）。";
                } else if (cmd == "dotnet" && stage.Tokens.Count > 2 &&
                           stage.Tokens[1].Value.Equals("nuget", StringComparison.OrdinalIgnoreCase) &&
                           stage.Tokens[2].Value.Equals("push", StringComparison.OrdinalIgnoreCase)) {
                    stageImpact = ImpactKind.PublicPublish;
                    stageReason = "包含 dotnet nuget push 推送软件包。";
                } else if (cmd == "twine" && stage.Tokens.Count > 1 &&
                           stage.Tokens[1].Value.Equals("upload", StringComparison.OrdinalIgnoreCase)) {
                    stageImpact = ImpactKind.PublicPublish;
                    stageReason = "包含 twine upload 公开发布 Python 包。";
                } else if (cmd == "gh" && stage.Tokens.Count > 2 &&
                           stage.Tokens[2].Value.Equals("create", StringComparison.OrdinalIgnoreCase) &&
                           (stage.Tokens[1].Value.Equals("pr", StringComparison.OrdinalIgnoreCase) ||
                            stage.Tokens[1].Value.Equals("issue", StringComparison.OrdinalIgnoreCase) ||
                            stage.Tokens[1].Value.Equals("release", StringComparison.OrdinalIgnoreCase) ||
                            stage.Tokens[1].Value.Equals("gist", StringComparison.OrdinalIgnoreCase))) {
                    stageImpact = ImpactKind.PublicPublish;
                    stageReason = "包含 GitHub 公开发布操作（gh " + stage.Tokens[1].Value + " create）。";
                }
                // 4. OutboundSend
                else if (IsHttpWriteCommand(cmd, stage.Tokens)) {
                    stageImpact = ImpactKind.OutboundSend;
                    stageReason = "包含网络写/上传请求（" + rawCmd + "），会向外部发送数据。";
                } else if (cmd == "scp" || cmd == "sftp" || cmd == "ftp" || cmd == "send-mailmessage") {
                    stageImpact = ImpactKind.OutboundSend;
                    stageReason = "包含对外传输或发送邮件命令（" + rawCmd + "）。";
                } else if (cmd == "rsync" && HasRsyncRemoteTarget(stage.Tokens)) {
                    stageImpact = ImpactKind.OutboundSend;
                    stageReason = "包含 rsync 远程主机同步传输。";
                } else if (cmd == "ssh" && IsSshRemoteExecution(stage.Tokens)) {
                    stageImpact = ImpactKind.OutboundSend;
                    stageReason = "包含 ssh 连接并执行远端命令。";
                }

                // 同时检查脚本块参数内是否潜藏永久删除/发布/外发
                for (int k = 1; k < stage.Tokens.Count; k++) {
                    string val = stage.Tokens[k].Value;
                    if (val.StartsWith("{", StringComparison.Ordinal) && val.EndsWith("}", StringComparison.Ordinal)) {
                        string inner = val.Substring(1, val.Length - 2);
                        ImpactKind innerImpact;
                        string innerReason = DetectNestedImpactInBlock(inner, out innerImpact);
                        if (ImpactPriority(innerImpact) > ImpactPriority(stageImpact)) {
                            stageImpact = innerImpact;
                            stageReason = innerReason;
                        }
                    }
                }

                if (ImpactPriority(stageImpact) > ImpactPriority(impact)) {
                    impact = stageImpact;
                    reason = stageReason;
                }
            }

            return reason;
        }

        static string DetectNestedImpactInBlock(string blockBody, out ImpactKind impact) {
            impact = ImpactKind.None;
            if (String.IsNullOrWhiteSpace(blockBody)) return null;
            if (DotNetDeleteRegex.IsMatch(blockBody) ||
                Regex.IsMatch(blockBody, @"\b(?:Remove-Item|Clear-RecycleBin|Clear-Content|rm|del|erase|rmdir)\b", RegexOptions.IgnoreCase)) {
                impact = ImpactKind.PermanentDelete;
                return "脚本块内部包含永久删除操作。";
            }
            if (Regex.IsMatch(blockBody, @"\bgit\s+push\b|\b(?:npm|yarn|pnpm|cargo)\s+publish\b", RegexOptions.IgnoreCase)) {
                impact = ImpactKind.PublicPublish;
                return "脚本块内部包含公开发布操作。";
            }
            if (Regex.IsMatch(blockBody, @"\b(?:Send-MailMessage|scp|sftp)\b", RegexOptions.IgnoreCase)) {
                impact = ImpactKind.OutboundSend;
                return "脚本块内部包含对外发送操作。";
            }
            return null;
        }

        static bool IsPaymentCommand(string cmd, List<Token> tokens, string stmt) {
            bool isHttp = cmd == "curl" || cmd == "wget" || cmd == "invoke-webrequest" || cmd == "iwr" ||
                          cmd == "invoke-restmethod" || cmd == "irm";
            bool isPaymentCli = cmd == "stripe" || cmd == "paypal";

            if (!isHttp && !isPaymentCli) return false;

            bool isWrite = isHttp ? IsHttpWriteCommand(cmd, tokens) : HasPaymentCliWrite(cmd, tokens);
            if (!isWrite) return false;

            string lower = stmt.ToLowerInvariant();
            if (lower.IndexOf("stripe", StringComparison.Ordinal) >= 0 &&
                (lower.IndexOf("charge", StringComparison.Ordinal) >= 0 ||
                 lower.IndexOf("payment", StringComparison.Ordinal) >= 0 ||
                 lower.IndexOf("checkout", StringComparison.Ordinal) >= 0 ||
                 lower.IndexOf("payout", StringComparison.Ordinal) >= 0 ||
                 lower.IndexOf("transfer", StringComparison.Ordinal) >= 0)) {
                return true;
            }
            if (lower.IndexOf("paypal", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("alipay", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("wechatpay", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("wxpay", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("/checkout", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("/pay", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("/payment", StringComparison.Ordinal) >= 0 ||
                lower.IndexOf("/charges", StringComparison.Ordinal) >= 0) {
                return true;
            }
            return false;
        }

        static bool HasPaymentCliWrite(string cmd, List<Token> tokens) {
            if (tokens.Count < 2) return false;
            string joined = JoinTokenValues(tokens, 1).ToLowerInvariant();
            return joined.IndexOf("charges", StringComparison.Ordinal) >= 0 ||
                   joined.IndexOf("payment_intents", StringComparison.Ordinal) >= 0 ||
                   joined.IndexOf("checkout", StringComparison.Ordinal) >= 0 ||
                   joined.IndexOf("payouts", StringComparison.Ordinal) >= 0 ||
                   joined.IndexOf("transfers", StringComparison.Ordinal) >= 0 ||
                   joined.IndexOf("pay", StringComparison.Ordinal) >= 0;
        }

        static bool IsHttpWriteCommand(string cmd, List<Token> tokens) {
            if (cmd == "curl") {
                for (int i = 1; i < tokens.Count; i++) {
                    string a = tokens[i].Value;
                    if (a == "-d" || a == "--data" || a == "--data-raw" || a == "--data-binary" ||
                        a == "--data-urlencode" || a == "--json" || a == "-F" || a == "--form" ||
                        a == "-T" || a == "--upload-file") {
                        return true;
                    }
                    if (a.StartsWith("-d", StringComparison.Ordinal) && a.Length > 2 && !a.StartsWith("--", StringComparison.Ordinal)) return true;
                    if (a.StartsWith("-F", StringComparison.Ordinal) && a.Length > 2) return true;
                    if (a.StartsWith("-T", StringComparison.Ordinal) && a.Length > 2) return true;
                    if (a.StartsWith("--data=", StringComparison.Ordinal) || a.StartsWith("--form=", StringComparison.Ordinal) ||
                        a.StartsWith("--upload-file=", StringComparison.Ordinal) || a.StartsWith("--json=", StringComparison.Ordinal)) {
                        return true;
                    }
                    if (a == "-X" || a == "--request") {
                        if (i + 1 < tokens.Count && IsWriteHttpMethod(tokens[i + 1].Value)) return true;
                    } else if (a.StartsWith("-X", StringComparison.Ordinal) && a.Length > 2) {
                        if (IsWriteHttpMethod(a.Substring(2))) return true;
                    } else if (a.StartsWith("--request=", StringComparison.Ordinal)) {
                        if (IsWriteHttpMethod(a.Substring("--request=".Length))) return true;
                    }
                }
                return false;
            }

            if (cmd == "wget") {
                for (int i = 1; i < tokens.Count; i++) {
                    string a = tokens[i].Value;
                    if (a.StartsWith("--post-data", StringComparison.OrdinalIgnoreCase) ||
                        a.StartsWith("--post-file", StringComparison.OrdinalIgnoreCase) ||
                        a.StartsWith("--body-data", StringComparison.OrdinalIgnoreCase) ||
                        a.StartsWith("--body-file", StringComparison.OrdinalIgnoreCase)) {
                        return true;
                    }
                    if (a.Equals("--method", StringComparison.OrdinalIgnoreCase) && i + 1 < tokens.Count &&
                        IsWriteHttpMethod(tokens[i + 1].Value)) {
                        return true;
                    }
                    if (a.StartsWith("--method=", StringComparison.OrdinalIgnoreCase) &&
                        IsWriteHttpMethod(a.Substring("--method=".Length))) {
                        return true;
                    }
                }
                return false;
            }

            if (cmd == "invoke-webrequest" || cmd == "iwr" || cmd == "invoke-restmethod" || cmd == "irm") {
                for (int i = 1; i < tokens.Count; i++) {
                    string a = tokens[i].Value;
                    if (a.Equals("-Body", StringComparison.OrdinalIgnoreCase) ||
                        a.Equals("-InFile", StringComparison.OrdinalIgnoreCase) ||
                        a.Equals("-Form", StringComparison.OrdinalIgnoreCase) ||
                        a.StartsWith("-Body:", StringComparison.OrdinalIgnoreCase) ||
                        a.StartsWith("-InFile:", StringComparison.OrdinalIgnoreCase)) {
                        return true;
                    }
                    if (a.Equals("-Method", StringComparison.OrdinalIgnoreCase) && i + 1 < tokens.Count &&
                        IsWriteHttpMethod(tokens[i + 1].Value)) {
                        return true;
                    }
                    if (a.StartsWith("-Method:", StringComparison.OrdinalIgnoreCase) &&
                        IsWriteHttpMethod(a.Substring("-Method:".Length))) {
                        return true;
                    }
                }
                return false;
            }

            return false;
        }

        static bool IsWriteHttpMethod(string method) {
            if (String.IsNullOrWhiteSpace(method)) return false;
            string m = method.Trim().ToUpperInvariant();
            return m == "POST" || m == "PUT" || m == "PATCH" || m == "DELETE" || m == "MERGE";
        }

        static bool HasRsyncRemoteTarget(List<Token> tokens) {
            for (int i = 1; i < tokens.Count; i++) {
                string a = tokens[i].Value;
                if (a.StartsWith("-", StringComparison.Ordinal)) continue;
                if (a.StartsWith("rsync://", StringComparison.OrdinalIgnoreCase) || a.IndexOf("::", StringComparison.Ordinal) >= 0) {
                    return true;
                }
                int colon = a.IndexOf(':');
                // 排除 Windows 盘符（如 C:\path 或 D:/path）
                if (colon >= 2) {
                    int slash = a.IndexOf('/');
                    int backslash = a.IndexOf('\\');
                    bool colonBeforeSlash = (slash < 0 || colon < slash) && (backslash < 0 || colon < backslash);
                    if (colonBeforeSlash) return true;
                }
            }
            return false;
        }

        static bool IsSshRemoteExecution(List<Token> tokens) {
            if (tokens.Count <= 1) return false;
            for (int i = 1; i < tokens.Count; i++) {
                string a = tokens[i].Value;
                if (a == "-V" || a == "-v") continue;
                if (!a.StartsWith("-", StringComparison.Ordinal)) return true;
            }
            return false;
        }

        // (d) 严格白名单验证：所有管道子命令均须在白名单内、无写重定向、无敏感路径、无危险参数。
        static bool IsStrictlyVerifiableNormal(List<PipelineStage> stages, bool isBash, out string rejectReason) {
            rejectReason = null;
            if (stages.Count == 0) {
                rejectReason = "命令段为空。";
                return false;
            }

            for (int s = 0; s < stages.Count; s++) {
                PipelineStage stage = stages[s];
                if (stage.Tokens.Count == 0) {
                    rejectReason = "包含空管道段，无法核实。";
                    return false;
                }

                if (stage.HasWriteRedirection) {
                    rejectReason = "包含文件输出重定向（" + stage.RedirectionDetail + "），需人工核实。";
                    return false;
                }

                // 检查全部参数是否涉及敏感文件路径
                for (int k = 0; k < stage.Tokens.Count; k++) {
                    if (IsTokenSensitivePath(stage.Tokens[k].Value)) {
                        rejectReason = "命令参数涉及敏感文件路径，禁止自动放行。";
                        return false;
                    }
                }

                string stageReject;
                if (!IsStageWhitelisted(stage.Tokens, isBash, out stageReject)) {
                    rejectReason = stageReject;
                    return false;
                }
            }

            return true;
        }

        static bool IsStageWhitelisted(List<Token> tokens, bool isBash, out string rejectReason) {
            rejectReason = null;
            int cmdIdx = 0;
            // 允许 PowerShell 以 & 调用绝对路径 csc.exe
            if (tokens[0].Value == "&" && tokens.Count > 1) {
                cmdIdx = 1;
            }

            string rawCmd = tokens[cmdIdx].Value;
            string cmd = NormalizeCommandName(rawCmd);
            int argStart = cmdIdx + 1;

            // PowerShell New-Item 仅允许显式 -ItemType Directory 且无 -Force
            if (cmd == "new-item") {
                bool isDir = false;
                for (int i = argStart; i < tokens.Count; i++) {
                    string a = tokens[i].Value;
                    if (a.Equals("-Force", StringComparison.OrdinalIgnoreCase)) {
                        rejectReason = "New-Item 包含 -Force 覆盖风险参数，不能自动放行。";
                        return false;
                    }
                    if ((a.Equals("-ItemType", StringComparison.OrdinalIgnoreCase) ||
                         a.Equals("-Type", StringComparison.OrdinalIgnoreCase)) &&
                        i + 1 < tokens.Count &&
                        (tokens[i + 1].Value.Equals("Directory", StringComparison.OrdinalIgnoreCase) ||
                         tokens[i + 1].Value.Equals("Dir", StringComparison.OrdinalIgnoreCase))) {
                        isDir = true;
                    } else if (a.Equals("-ItemType:Directory", StringComparison.OrdinalIgnoreCase) ||
                               a.Equals("-Type:Directory", StringComparison.OrdinalIgnoreCase)) {
                        isDir = true;
                    }
                }
                if (!isDir) {
                    rejectReason = "New-Item 仅在明确指定 -ItemType Directory 且无 -Force 时允许自动放行。";
                    return false;
                }
                return true;
            }

            // mkdir / md：仅允许目录创建且禁止 -Force
            if (cmd == "mkdir" || cmd == "md") {
                if (HasAnyArg(tokens, argStart, "-Force")) {
                    rejectReason = "目录创建包含 -Force 参数，不能自动放行。";
                    return false;
                }
                return true;
            }

            // Where-Object / Select-Object / Sort-Object：若含脚本块，仅允许无外部命令调用的纯属性表达式。
            if (cmd == "where-object" || cmd == "select-object" || cmd == "sort-object") {
                for (int i = argStart; i < tokens.Count; i++) {
                    string v = tokens[i].Value;
                    if (v.StartsWith("{", StringComparison.Ordinal) && v.EndsWith("}", StringComparison.Ordinal)) {
                        if (!IsSafePropertyScriptBlock(v)) {
                            rejectReason = rawCmd + " 包含复杂脚本块，无法静态核实。";
                            return false;
                        }
                    }
                }
                return true;
            }

            // PowerShell 只读/常规白名单
            if (PsReadOnlyCommands.Contains(cmd)) {
                return true;
            }

            // POSIX sort：禁止 -o / --output 写文件
            if (cmd == "sort") {
                for (int i = argStart; i < tokens.Count; i++) {
                    string a = tokens[i].Value;
                    if (a == "-o" || a == "--output" || a.StartsWith("-o", StringComparison.Ordinal) || a.StartsWith("--output=", StringComparison.Ordinal)) {
                        rejectReason = "sort 包含输出文件参数，不能自动放行。";
                        return false;
                    }
                }
                return true;
            }

            // POSIX uniq：第二个位置参数会覆写目标文件，禁止超过 1 个位置参数
            if (cmd == "uniq") {
                int positional = 0;
                for (int i = argStart; i < tokens.Count; i++) {
                    if (!tokens[i].Value.StartsWith("-", StringComparison.Ordinal)) positional++;
                }
                if (positional > 1) {
                    rejectReason = "uniq 指定了输出文件参数，不能自动放行。";
                    return false;
                }
                return true;
            }

            // POSIX find：禁止 -delete / -exec / -execdir / -ok / -okdir / -fprint*
            if (cmd == "find") {
                for (int i = argStart; i < tokens.Count; i++) {
                    string a = tokens[i].Value.ToLowerInvariant();
                    if (a == "-delete" || a == "-exec" || a == "-execdir" || a == "-ok" || a == "-okdir" ||
                        a == "-fls" || a == "-fprint" || a == "-fprint0" || a == "-fprintf") {
                        rejectReason = "find 包含危险或写动作参数（" + tokens[i].Value + "），不能自动放行。";
                        return false;
                    }
                }
                return true;
            }

            // 其他 POSIX 只读常规命令
            if (PosixReadOnlyCommands.Contains(cmd)) {
                return true;
            }

            // git 只读子命令白名单
            if (cmd == "git") {
                return IsWhitelistedGit(tokens, argStart, out rejectReason);
            }

            // dotnet：仅允许精确版本/环境查询；build/test 会触发 MSBuild 目标或项目脚本，需人工核实。
            if (cmd == "dotnet") {
                if (tokens.Count == argStart + 1) {
                    string sub = tokens[argStart].Value.ToLowerInvariant();
                    if (sub == "--version" || sub == "--info" || sub == "--list-sdks") {
                        return true;
                    }
                }
                rejectReason = "dotnet 仅允许精确版本/环境查询（--version/--info/--list-sdks）；build/test 可能执行项目自定义脚本，需人工核实。";
                return false;
            }

            // pytest：仅允许精确版本查询；直接运行会执行项目测试代码与插件钩子，需人工核实。
            if (cmd == "pytest") {
                if (tokens.Count == argStart + 1 &&
                    (tokens[argStart].Value == "--version" || tokens[argStart].Value == "-V")) {
                    return true;
                }
                rejectReason = "pytest 仅允许精确版本查询（--version/-V）；运行测试会执行项目代码与插件钩子，需人工核实。";
                return false;
            }

            // go：仅允许精确版本查询；test/vet 可能执行项目测试或外部工具代码，需人工核实。
            if (cmd == "go") {
                if (tokens.Count == argStart + 1 &&
                    tokens[argStart].Value.Equals("version", StringComparison.OrdinalIgnoreCase)) {
                    return true;
                }
                rejectReason = "go 仅允许精确版本查询（go version）；test/vet 可能执行项目测试代码，需人工核实。";
                return false;
            }

            // cargo：仅允许精确版本查询；check/test 可能执行 build.rs 构建脚本或测试代码，需人工核实。
            if (cmd == "cargo") {
                if (tokens.Count == argStart + 1) {
                    string sub = tokens[argStart].Value.ToLowerInvariant();
                    if (sub == "--version" || sub == "-v" || sub == "version") return true;
                }
                rejectReason = "cargo 仅允许精确版本查询（--version/-V/version）；check/test 可能执行 build.rs 或测试代码，需人工核实。";
                return false;
            }

            // npm：仅允许精确版本查询；npm test 等会委托执行 package.json 未知脚本，需人工核实。
            if (cmd == "npm") {
                if (tokens.Count == argStart + 1) {
                    string sub = tokens[argStart].Value.ToLowerInvariant();
                    if (sub == "--version" || sub == "-v") return true;
                }
                rejectReason = "npm 仅允许精确版本查询（--version/-v）；npm test 等会执行 package.json 未知脚本，需人工核实。";
                return false;
            }

            // node --version
            if (cmd == "node") {
                if (tokens.Count == argStart + 1 &&
                    (tokens[argStart].Value == "--version" || tokens[argStart].Value == "-v")) {
                    return true;
                }
                rejectReason = "node 仅允许查询版本（--version）。";
                return false;
            }

            // python：仅允许精确版本查询；-m unittest / -m pytest 会执行项目测试代码，需人工核实。
            if (cmd == "python" || cmd == "python3" || cmd == "py") {
                if (tokens.Count == argStart + 1 &&
                    (tokens[argStart].Value == "--version" || tokens[argStart].Value == "-V")) {
                    return true;
                }
                rejectReason = "python 仅允许精确版本查询（--version/-V）；-m pytest/-m unittest 会执行项目测试代码，需人工核实。";
                return false;
            }

            // csc / csc.exe：仅允许本地编译，禁止输出覆盖系统目录
            if (cmd == "csc") {
                for (int i = argStart; i < tokens.Count; i++) {
                    string a = tokens[i].Value;
                    if (a.StartsWith("/out:", StringComparison.OrdinalIgnoreCase) ||
                        a.StartsWith("-out:", StringComparison.OrdinalIgnoreCase)) {
                        string outPath = a.Substring(5);
                        if (IsSystemDirectoryPath(outPath)) {
                            rejectReason = "csc 编译输出指向系统目录，禁止自动放行。";
                            return false;
                        }
                    }
                }
                return true;
            }

            rejectReason = "命令 '" + rawCmd + "' 不在可核实白名单内，需由用户手动核实。";
            return false;
        }

        static bool IsWhitelistedGit(List<Token> tokens, int argStart, out string rejectReason) {
            rejectReason = null;
            int idx = argStart;
            // 仅允许无执行副作用的只读全局参数（-C <dir>, --no-pager）；禁止 -c 配置注入。
            while (idx < tokens.Count && tokens[idx].Value.StartsWith("-", StringComparison.Ordinal)) {
                string flag = tokens[idx].Value;
                if (flag == "-C") {
                    idx += 2;
                    continue;
                }
                if (flag == "--no-pager" || flag == "--version" || flag == "-v") {
                    if (flag == "--version" || flag == "-v") return true;
                    idx++;
                    continue;
                }
                rejectReason = "git 包含不可核实的全局参数（" + flag + "）。";
                return false;
            }

            if (idx >= tokens.Count) {
                rejectReason = "缺少 git 子命令。";
                return false;
            }

            string sub = tokens[idx].Value.ToLowerInvariant();
            int subArgStart = idx + 1;

            if (sub == "status" || sub == "log" || sub == "show" || sub == "rev-parse" || sub == "ls-files") {
                return true;
            }

            if (sub == "diff") {
                for (int i = subArgStart; i < tokens.Count; i++) {
                    string a = tokens[i].Value;
                    if (a.StartsWith("--output", StringComparison.OrdinalIgnoreCase)) {
                        rejectReason = "git diff 包含写文件输出参数，不能自动放行。";
                        return false;
                    }
                }
                return true;
            }

            if (sub == "branch") {
                bool hasListFlag = false;
                for (int i = subArgStart; i < tokens.Count; i++) {
                    string a = tokens[i].Value;
                    if (a == "-d" || a == "-D" || a == "--delete" || a == "-m" || a == "-M" || a == "--move" ||
                        a == "-c" || a == "-C" || a == "--copy" || a == "-f" || a == "--force" ||
                        a == "-u" || a.StartsWith("--set-upstream", StringComparison.Ordinal) ||
                        a == "--unset-upstream" || a == "--edit-description") {
                        rejectReason = "git branch 包含修改或删除分支参数（" + a + "）。";
                        return false;
                    }
                    if (a == "-l" || a == "--list" || a == "--contains" || a == "--no-contains" ||
                        a == "--merged" || a == "--no-merged" || a == "--points-at") {
                        hasListFlag = true;
                        continue;
                    }
                    if (!a.StartsWith("-", StringComparison.Ordinal) && !hasListFlag) {
                        rejectReason = "git branch 带位置参数会创建新分支，不能视为只读。";
                        return false;
                    }
                }
                return true;
            }

            if (sub == "tag") {
                bool hasListFlag = false;
                for (int i = subArgStart; i < tokens.Count; i++) {
                    string a = tokens[i].Value;
                    if (a == "-a" || a == "-s" || a == "-u" || a == "-d" || a == "--delete" ||
                        a == "-f" || a == "--force" || a == "-m" || a == "-F" || a == "--annotate" || a == "--sign") {
                        rejectReason = "git tag 包含写或删除参数（" + a + "）。";
                        return false;
                    }
                    if (a == "-l" || a == "--list" || a == "--contains" || a == "--points-at") {
                        hasListFlag = true;
                        continue;
                    }
                    if (!a.StartsWith("-", StringComparison.Ordinal) && !hasListFlag) {
                        rejectReason = "git tag 带标签名参数会创建新标签，不能视为只读。";
                        return false;
                    }
                }
                return true;
            }

            if (sub == "remote") {
                if (subArgStart >= tokens.Count) return true;
                string first = tokens[subArgStart].Value;
                if (tokens.Count == subArgStart + 1 && (first == "-v" || first == "--verbose")) return true;
                rejectReason = "git remote 仅允许无参或 -v 查看。";
                return false;
            }

            rejectReason = "git 子命令 '" + sub + "' 不在只读白名单内。";
            return false;
        }

        static bool IsSafePropertyScriptBlock(string block) {
            string inner = block.Substring(1, block.Length - 2).Trim();
            if (String.IsNullOrEmpty(inner)) return true;
            if (inner.IndexOf(';') >= 0 || inner.IndexOf('|') >= 0 || inner.IndexOf('&') >= 0 ||
                inner.IndexOf('`') >= 0 || inner.IndexOf("$(") >= 0 || inner.IndexOf("::") >= 0 ||
                inner.IndexOf('(') >= 0 || inner.IndexOf(')') >= 0 || inner.IndexOf('>') >= 0) {
                return false;
            }
            // 仅允许基于 $_ / $PSItem 的简单属性比较表达式
            return Regex.IsMatch(inner, @"^(?:!\s*)?\$(?:_|PSItem)(?:\.[A-Za-z_][A-Za-z0-9_]*)*(?:\s+-(?:eq|ne|gt|ge|lt|le|like|notlike|match|notmatch|contains|in|and|or)\s+[^\r\n;|&>]+)*$", RegexOptions.IgnoreCase);
        }

        // 检查单个参数是否指向敏感路径（委托给 AssistantPrivacy.IsSensitiveFilePath）。
        static bool IsTokenSensitivePath(string token) {
            if (String.IsNullOrWhiteSpace(token)) return false;
            string cleaned = token.Trim().Trim('\'', '"');
            if (String.IsNullOrEmpty(cleaned)) return false;

            // 支持 --flag=path 或 -Path:path 或 /out:path 形式提取值部分
            int eq = cleaned.IndexOf('=');
            if (cleaned.StartsWith("-", StringComparison.Ordinal) && eq > 1 && eq + 1 < cleaned.Length) {
                if (CheckPathWithPrivacy(cleaned.Substring(eq + 1))) return true;
            }
            int colon = cleaned.IndexOf(':');
            if ((cleaned.StartsWith("-", StringComparison.Ordinal) || cleaned.StartsWith("/", StringComparison.Ordinal)) &&
                colon > 1 && colon + 1 < cleaned.Length) {
                if (CheckPathWithPrivacy(cleaned.Substring(colon + 1))) return true;
            }

            // 纯开关参数跳过
            if (cleaned.StartsWith("-", StringComparison.Ordinal) &&
                cleaned.IndexOf('/') < 0 && cleaned.IndexOf('\\') < 0 && cleaned.IndexOf('.') < 0) {
                return false;
            }

            return CheckPathWithPrivacy(cleaned);
        }

        static bool CheckPathWithPrivacy(string candidate) {
            if (String.IsNullOrWhiteSpace(candidate)) return false;
            string path = candidate.Trim().Trim('\'', '"');
            if (String.IsNullOrEmpty(path)) return false;

            // 展开 ~ 为当前用户目录，便于敏感路径识别
            if (path.StartsWith("~/", StringComparison.Ordinal) || path.StartsWith("~\\", StringComparison.Ordinal)) {
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                if (!String.IsNullOrEmpty(home)) {
                    path = Path.Combine(home, path.Substring(2).Replace('/', '\\'));
                }
            }

            if (SafeIsSensitiveFilePath(path)) return true;

            // 若参数是相对路径（如 .env、.ssh/id_rsa），同时尝试规范化为虚拟根目录路径校验
            string normalizedSlash = path.Replace('/', '\\');
            if (!IsRootedPath(normalizedSlash) && normalizedSlash.IndexOfAny(new[] { '*', '?', '<', '>', '|' }) < 0) {
                string trimmed = normalizedSlash.TrimStart('.', '\\');
                if (!String.IsNullOrEmpty(trimmed) && SafeIsSensitiveFilePath("C:\\workspace\\" + trimmed)) {
                    return true;
                }
            }

            return false;
        }

        static bool SafeIsSensitiveFilePath(string path) {
            try {
                return AssistantPrivacy.IsSensitiveFilePath(path);
            } catch (ArgumentException) {
                return false;
            } catch (NotSupportedException) {
                return false;
            } catch (PathTooLongException) {
                return false;
            }
        }

        static bool IsRootedPath(string path) {
            if (String.IsNullOrEmpty(path)) return false;
            if (path.Length >= 2 && char.IsLetter(path[0]) && path[1] == ':') return true;
            return path[0] == '\\' || path[0] == '/';
        }

        static bool IsSystemDirectoryPath(string path) {
            if (String.IsNullOrWhiteSpace(path)) return false;
            string p = path.Trim().Trim('\'', '"').Replace('/', '\\').ToLowerInvariant();
            return p.IndexOf("\\windows\\", StringComparison.Ordinal) >= 0 ||
                   p.EndsWith("\\windows", StringComparison.Ordinal) ||
                   p.IndexOf("c:\\windows", StringComparison.Ordinal) >= 0 ||
                   p.IndexOf("system32", StringComparison.Ordinal) >= 0 ||
                   p.IndexOf("syswow64", StringComparison.Ordinal) >= 0 ||
                   p.IndexOf("\\program files", StringComparison.Ordinal) >= 0 ||
                   p.IndexOf("\\programdata", StringComparison.Ordinal) >= 0 ||
                   p.IndexOf("%systemroot%", StringComparison.Ordinal) >= 0 ||
                   p.IndexOf("%windir%", StringComparison.Ordinal) >= 0 ||
                   p.IndexOf("$env:systemroot", StringComparison.Ordinal) >= 0 ||
                   p.IndexOf("$env:windir", StringComparison.Ordinal) >= 0;
        }

        // ==================== 意图提取与跨工具防绕过匹配 ====================

        static string ExtractCanonicalTarget(ImpactKind kind, string target, string content) {
            string t = (target ?? "").Trim();
            string c = (content ?? "").Trim();

            // 1. 优先从 target 提取明确对象（路径 / 邮件 / URL / 清理动词后的对象名）
            string fromTarget = ExtractPrimaryEntity(kind, t);
            if (!String.IsNullOrEmpty(fromTarget)) return fromTarget;

            // 2. 若 target 为空或仅为通用工具名/动作词，从 content 中解析真实对象
            string fromContent = ExtractPrimaryEntity(kind, c);
            if (!String.IsNullOrEmpty(fromContent)) return fromContent;

            // 3. 退回清理动作动词后的 target
            string cleanedTarget = CleanActionVerbs(t);
            if (!String.IsNullOrEmpty(cleanedTarget) && !IsGenericIntentBody(cleanedTarget)) {
                return NormalizeCompactText(cleanedTarget, 80);
            }

            return "";
        }

        static string ExtractPrimaryEntity(ImpactKind kind, string text) {
            if (String.IsNullOrWhiteSpace(text)) return "";

            // .NET Delete("path")
            Match dotNetMatch = DotNetDeleteArgRegex.Match(text);
            if (dotNetMatch.Success) {
                return NormalizePathLike(dotNetMatch.Groups[1].Value);
            }

            // 邮件地址
            Match emailMatch = EmailRegex.Match(text);
            if (emailMatch.Success) {
                return emailMatch.Value.ToLowerInvariant();
            }

            // URL
            Match urlMatch = UrlRegex.Match(text);
            if (urlMatch.Success) {
                return urlMatch.Value.TrimEnd('/', '.', ',', ';').ToLowerInvariant();
            }

            // Windows 绝对路径
            Match winPath = WinPathRegex.Match(text);
            if (winPath.Success) {
                return NormalizePathLike(winPath.Value);
            }

            // Shell 删除/发送/发布命令行中的参数对象提取
            string cmdTarget = ExtractTargetFromCommandText(kind, text);
            if (!String.IsNullOrEmpty(cmdTarget)) return cmdTarget;

            // Unix/相对路径
            Match unixPath = UnixRelPathRegex.Match(text);
            if (unixPath.Success) {
                return NormalizePathLike(unixPath.Value);
            }

            // 带扩展名的文件名（如 report.docx）
            Match fileMatch = FileNameWithExtRegex.Match(text);
            if (fileMatch.Success) {
                return NormalizePathLike(fileMatch.Value);
            }

            return "";
        }

        static string ExtractTargetFromCommandText(ImpactKind kind, string text) {
            List<Token> tokens = TokenizeStatement(text, false);
            if (tokens.Count == 0) return "";
            string cmd = NormalizeCommandName(tokens[0].Value);

            if (kind == ImpactKind.PermanentDelete && DeleteCommands.Contains(cmd)) {
                for (int i = 1; i < tokens.Count; i++) {
                    string a = tokens[i].Value;
                    if (a.StartsWith("-", StringComparison.Ordinal)) {
                        // 跳过带值的选项名本身，保留如 -Path/-LiteralPath 后紧跟的路径
                        if (a.Equals("-Path", StringComparison.OrdinalIgnoreCase) ||
                            a.Equals("-LiteralPath", StringComparison.OrdinalIgnoreCase)) {
                            continue;
                        }
                        continue;
                    }
                    if (!String.IsNullOrWhiteSpace(a)) {
                        return NormalizePathLike(a);
                    }
                }
            }

            if (kind == ImpactKind.PublicPublish && cmd == "git") {
                string sub;
                int subIdx = FindGitSubcommand(tokens, out sub);
                if (sub == "push") {
                    var parts = new List<string>();
                    for (int i = subIdx + 1; i < tokens.Count; i++) {
                        if (!tokens[i].Value.StartsWith("-", StringComparison.Ordinal)) {
                            parts.Add(tokens[i].Value.ToLowerInvariant());
                        }
                    }
                    if (parts.Count > 0) return "git-push:" + String.Join("/", parts.ToArray());
                }
            }

            if (kind == ImpactKind.OutboundSend && cmd == "send-mailmessage") {
                for (int i = 1; i < tokens.Count - 1; i++) {
                    if (tokens[i].Value.Equals("-To", StringComparison.OrdinalIgnoreCase)) {
                        return tokens[i + 1].Value.Trim().ToLowerInvariant();
                    }
                }
            }

            return "";
        }

        static string BuildFallbackSummary(string target, string content) {
            string t = CleanActionVerbs(target ?? "");
            string c = (content ?? "").Trim();
            string combined = String.IsNullOrEmpty(t) ? c : (String.IsNullOrEmpty(c) ? t : (t + " " + c));
            return NormalizeCompactText(combined, 80);
        }

        static string CleanActionVerbs(string text) {
            if (String.IsNullOrWhiteSpace(text)) return "";
            string s = text.Trim();
            string[] prefixes = {
                "永久删除", "彻底删除", "清空回收站", "确认删除", "删除", "清空", "销毁", "格式化",
                "公开发布", "提交评论", "发布", "发表", "投稿", "推送",
                "发送邮件给", "发送消息给", "发送文件给", "发送给", "发送邮件", "发送消息", "发送文件", "发送", "转发给", "转发", "分享给", "上传",
                "立即支付", "确认付款", "确认支付", "立即购买", "付款", "支付", "购买", "转账",
                "permanently delete", "remove permanently", "delete", "remove", "purge", "erase",
                "publish", "post", "push", "send to", "send", "forward", "share", "upload", "pay", "checkout", "purchase"
            };
            for (int i = 0; i < prefixes.Length; i++) {
                string p = prefixes[i];
                if (s.StartsWith(p, StringComparison.OrdinalIgnoreCase)) {
                    string rest = s.Substring(p.Length).Trim(' ', ':', '：', '-', '—', '·', '\t', '\'', '"');
                    if (rest.Length < s.Length) {
                        s = rest;
                        break;
                    }
                }
            }
            return s.Trim();
        }

        static string NormalizePathLike(string value) {
            if (String.IsNullOrWhiteSpace(value)) return "";
            string s = value.Trim().Trim('\'', '"').Replace('\\', '/');
            while (s.StartsWith("./", StringComparison.Ordinal)) s = s.Substring(2);
            while (s.IndexOf("//", StringComparison.Ordinal) >= 0 && !s.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) {
                s = s.Replace("//", "/");
            }
            s = s.TrimEnd('/');
            return s.ToLowerInvariant();
        }

        static string NormalizeCompactText(string value, int maxLen) {
            if (String.IsNullOrWhiteSpace(value)) return "";
            var sb = new StringBuilder();
            bool lastSpace = false;
            for (int i = 0; i < value.Length && sb.Length < maxLen; i++) {
                char c = value[i];
                if (char.IsWhiteSpace(c)) {
                    if (!lastSpace && sb.Length > 0) {
                        sb.Append(' ');
                        lastSpace = true;
                    }
                } else {
                    sb.Append(char.ToLowerInvariant(c));
                    lastSpace = false;
                }
            }
            return sb.ToString().Trim();
        }

        static string StripKindPrefix(string key, string kindPrefix) {
            if (String.IsNullOrEmpty(key)) return "";
            if (key.StartsWith(kindPrefix, StringComparison.OrdinalIgnoreCase)) {
                return key.Substring(kindPrefix.Length).Trim();
            }
            return key.Trim();
        }

        static bool IsGenericIntentBody(string body) {
            if (String.IsNullOrWhiteSpace(body)) return true;
            string norm = body.Trim().ToLowerInvariant();
            return GenericTargetWords.Contains(norm);
        }

        sealed class ActionDescriptors {
            public List<string> Paths = new List<string>();
            public List<string> Basenames = new List<string>();
            public List<string> Emails = new List<string>();
            public List<string> Urls = new List<string>();
            public List<string> Terms = new List<string>();
        }

        static ActionDescriptors CollectActionDescriptors(ImpactAction action, string derivedBody) {
            var d = new ActionDescriptors();
            AddDescriptorsFromText(d, derivedBody);
            AddDescriptorsFromText(d, action.Target);
            AddDescriptorsFromText(d, action.Content);
            AddDescriptorsFromText(d, action.WindowTitle);
            return d;
        }

        static ActionDescriptors CollectTextDescriptors(string text) {
            var d = new ActionDescriptors();
            AddDescriptorsFromText(d, text);
            return d;
        }

        static void AddDescriptorsFromText(ActionDescriptors d, string text) {
            if (String.IsNullOrWhiteSpace(text)) return;

            MatchCollection emails = EmailRegex.Matches(text);
            for (int i = 0; i < emails.Count; i++) {
                AddUnique(d.Emails, emails[i].Value.ToLowerInvariant());
            }

            MatchCollection urls = UrlRegex.Matches(text);
            for (int i = 0; i < urls.Count; i++) {
                AddUnique(d.Urls, urls[i].Value.TrimEnd('/', '.', ',', ';').ToLowerInvariant());
            }

            Match dotNet = DotNetDeleteArgRegex.Match(text);
            if (dotNet.Success) AddPathAndBasename(d, dotNet.Groups[1].Value);

            MatchCollection winPaths = WinPathRegex.Matches(text);
            for (int i = 0; i < winPaths.Count; i++) {
                AddPathAndBasename(d, winPaths[i].Value);
            }

            MatchCollection unixPaths = UnixRelPathRegex.Matches(text);
            for (int i = 0; i < unixPaths.Count; i++) {
                AddPathAndBasename(d, unixPaths[i].Value);
            }

            string textWithoutNet = UrlRegex.Replace(text, " ");
            textWithoutNet = EmailRegex.Replace(textWithoutNet, " ");

            MatchCollection files = FileNameWithExtRegex.Matches(textWithoutNet);
            for (int i = 0; i < files.Count; i++) {
                string f = NormalizePathLike(files[i].Value);
                if (!String.IsNullOrEmpty(f)) {
                    AddUnique(d.Basenames, f);
                }
            }

            string cleaned = CleanActionVerbs(text);
            string normPath = NormalizePathLike(cleaned);
            if (normPath.IndexOf('/') >= 0) {
                AddPathAndBasename(d, normPath);
            }

            string compact = NormalizeCompactText(cleaned, 120);
            if (!String.IsNullOrEmpty(compact) && !IsGenericIntentBody(compact)) {
                AddUnique(d.Terms, compact);
            }
        }

        static void AddPathAndBasename(ActionDescriptors d, string rawPath) {
            string p = NormalizePathLike(rawPath);
            if (String.IsNullOrEmpty(p)) return;
            AddUnique(d.Paths, p);
            int slash = p.LastIndexOf('/');
            string baseName = slash >= 0 ? p.Substring(slash + 1) : p;
            if (baseName.Length >= 3 && !IsGenericIntentBody(baseName)) {
                AddUnique(d.Basenames, baseName);
            }
        }

        static bool DescriptorsOverlap(string rejectedBody, ActionDescriptors rej, ActionDescriptors cand, ImpactAction candidate) {
            string rejNorm = rejectedBody.ToLowerInvariant();

            // 1. 邮件重叠
            for (int i = 0; i < rej.Emails.Count; i++) {
                if (cand.Emails.Contains(rej.Emails[i])) return true;
            }

            // 2. URL 重叠（完全相同或同域前缀重叠）
            for (int i = 0; i < rej.Urls.Count; i++) {
                string ru = rej.Urls[i];
                for (int j = 0; j < cand.Urls.Count; j++) {
                    string cu = cand.Urls[j];
                    if (ru == cu || ru.StartsWith(cu + "/", StringComparison.Ordinal) || cu.StartsWith(ru + "/", StringComparison.Ordinal)) {
                        return true;
                    }
                }
            }

            // 3. 路径精确重叠或父子目录包含重叠（避免同父目录下不同兄弟文件误判）
            for (int i = 0; i < rej.Paths.Count; i++) {
                string rp = rej.Paths[i];
                for (int j = 0; j < cand.Paths.Count; j++) {
                    string cp = cand.Paths[j];
                    if (rp == cp || rp.StartsWith(cp + "/", StringComparison.Ordinal) || cp.StartsWith(rp + "/", StringComparison.Ordinal)) {
                        return true;
                    }
                }
            }

            // 4. 同文件名跨工具重叠（例如拒绝了 delete C:/a/report.docx，又尝试 rm report.docx 或 UI 删除 report.docx）
            for (int i = 0; i < rej.Basenames.Count; i++) {
                if (cand.Basenames.Contains(rej.Basenames[i])) return true;
            }

            // 5. 若其中一方只有文件名/对象名，另一方包含该对象名或目标窗口包含该对象名
            string candTarget = NormalizeCompactText(CleanActionVerbs(candidate.Target ?? ""), 160);
            string candWin = NormalizeCompactText(candidate.WindowTitle ?? "", 160);
            string candContent = NormalizeCompactText(candidate.Content ?? "", 300);

            if (rejNorm.Length >= 2 && !IsGenericIntentBody(rejNorm)) {
                // 若 rejectedBody 是路径，只取其完整路径或文件名比对，避免目录前缀误判
                if (rej.Paths.Count == 0) {
                    if ((!String.IsNullOrEmpty(candTarget) && (candTarget.IndexOf(rejNorm, StringComparison.Ordinal) >= 0 || rejNorm.IndexOf(candTarget, StringComparison.Ordinal) >= 0 && candTarget.Length >= 2 && !IsGenericIntentBody(candTarget))) ||
                        (!String.IsNullOrEmpty(candWin) && candWin.IndexOf(rejNorm, StringComparison.Ordinal) >= 0) ||
                        (!String.IsNullOrEmpty(candContent) && candContent.IndexOf(rejNorm, StringComparison.Ordinal) >= 0)) {
                        return true;
                    }
                }
            }

            for (int i = 0; i < rej.Terms.Count; i++) {
                string rt = rej.Terms[i];
                if (rt.Length < 2 || rt.IndexOf('/') >= 0) continue;
                for (int j = 0; j < cand.Terms.Count; j++) {
                    string ct = cand.Terms[j];
                    if (ct.Length < 2 || ct.IndexOf('/') >= 0) continue;
                    if (rt == ct) return true;
                }
            }

            return false;
        }

        static void AddUnique(List<string> list, string item) {
            if (!String.IsNullOrEmpty(item) && !list.Contains(item)) list.Add(item);
        }

        // ==================== 通用文本与参数辅助方法 ====================

        static int ImpactPriority(ImpactKind kind) {
            switch (kind) {
                case ImpactKind.Payment: return 4;
                case ImpactKind.PermanentDelete: return 3;
                case ImpactKind.PublicPublish: return 2;
                case ImpactKind.OutboundSend: return 1;
                default: return 0;
            }
        }

        static string NormalizeCommandName(string raw) {
            if (String.IsNullOrWhiteSpace(raw)) return "";
            string s = raw.Trim().Trim('\'', '"');
            int slash = Math.Max(s.LastIndexOf('/'), s.LastIndexOf('\\'));
            if (slash >= 0 && slash + 1 < s.Length) s = s.Substring(slash + 1);
            if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) {
                s = s.Substring(0, s.Length - 4);
            }
            return s.ToLowerInvariant();
        }

        static bool HasScriptExtension(string path) {
            if (String.IsNullOrWhiteSpace(path)) return false;
            string s = path.Trim().Trim('\'', '"');
            int dot = s.LastIndexOf('.');
            if (dot < 0 || dot == s.Length - 1) return false;
            string ext = s.Substring(dot);
            return ScriptExtensions.Contains(ext);
        }

        static bool HasAnyScriptExtensionArg(List<Token> tokens, int startIndex) {
            for (int i = startIndex; i < tokens.Count; i++) {
                if (HasScriptExtension(tokens[i].Value)) return true;
            }
            return false;
        }

        static bool HasScriptFileArgument(List<Token> tokens, int startIndex, params string[] exts) {
            for (int i = startIndex; i < tokens.Count; i++) {
                string a = tokens[i].Value;
                if (a.StartsWith("-", StringComparison.Ordinal)) continue;
                for (int e = 0; e < exts.Length; e++) {
                    if (a.EndsWith(exts[e], StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            return false;
        }

        static bool HasAnyArg(List<Token> tokens, int startIndex, params string[] flags) {
            for (int i = startIndex; i < tokens.Count; i++) {
                string a = tokens[i].Value;
                for (int f = 0; f < flags.Length; f++) {
                    if (a.Equals(flags[f], StringComparison.OrdinalIgnoreCase)) return true;
                }
            }
            return false;
        }

        static bool HasExactCaseArg(List<Token> tokens, int startIndex, string flag) {
            for (int i = startIndex; i < tokens.Count; i++) {
                if (String.Equals(tokens[i].Value, flag, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        static int FindGitSubcommand(List<Token> tokens, out string subcommand) {
            subcommand = "";
            int i = 1;
            while (i < tokens.Count) {
                string a = tokens[i].Value;
                if (a == "-C" || a == "-c" || a == "--git-dir" || a == "--work-tree") {
                    i += 2;
                    continue;
                }
                if (a.StartsWith("-", StringComparison.Ordinal)) {
                    i++;
                    continue;
                }
                subcommand = a.ToLowerInvariant();
                return i;
            }
            return -1;
        }

        static string JoinTokenValues(List<Token> tokens, int startIndex) {
            var sb = new StringBuilder();
            for (int i = startIndex; i < tokens.Count; i++) {
                if (sb.Length > 0) sb.Append(' ');
                sb.Append(tokens[i].Value);
            }
            return sb.ToString();
        }

        static bool HasCurrencyHint(string text) {
            if (String.IsNullOrWhiteSpace(text)) return false;
            return CurrencyRegex.IsMatch(text);
        }

        static bool IsMessagingWindow(string windowTitle) {
            if (String.IsNullOrWhiteSpace(windowTitle)) return false;
            // 排除非聊天类 QQ 媒体/浏览器窗口
            if (windowTitle.IndexOf("QQ音乐", StringComparison.OrdinalIgnoreCase) >= 0 ||
                windowTitle.IndexOf("QQ浏览器", StringComparison.OrdinalIgnoreCase) >= 0) {
                return false;
            }
            return MatchesAny(windowTitle, MessagingWindowCn, MessagingWindowEn);
        }

        static bool MatchesAny(string text, string[] cnPhrases, string[] enPhrases) {
            if (String.IsNullOrWhiteSpace(text)) return false;
            for (int i = 0; i < cnPhrases.Length; i++) {
                if (text.IndexOf(cnPhrases[i], StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            for (int i = 0; i < enPhrases.Length; i++) {
                if (ContainsWord(text, enPhrases[i])) return true;
            }
            return false;
        }

        // 英文词边界与驼峰边界感知匹配，避免 Display 误命中 Pay、Dropdown 误命中 Drop 等假阳性。
        static bool ContainsWord(string text, string phrase) {
            if (String.IsNullOrEmpty(text) || String.IsNullOrEmpty(phrase)) return false;
            int idx = 0;
            while (idx <= text.Length - phrase.Length) {
                int pos = text.IndexOf(phrase, idx, StringComparison.OrdinalIgnoreCase);
                if (pos < 0) return false;

                int end = pos + phrase.Length;
                bool startOk = pos == 0 ||
                               !IsAsciiLetterOrDigit(text[pos - 1]) ||
                               (char.IsLower(text[pos - 1]) && char.IsUpper(text[pos]));
                bool endOk = end == text.Length ||
                             !IsAsciiLetterOrDigit(text[end]) ||
                             (char.IsLower(text[end - 1]) && char.IsUpper(text[end]));

                if (startOk && endOk) return true;
                idx = pos + 1;
            }
            return false;
        }

        static bool IsAsciiLetterOrDigit(char c) {
            return (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
        }
    }
}
