// 支持 PowerShell 与 Git Bash 命令执行、Windows Job Object 进程树追踪、单步 UAC 提权，
// 以及普通模式逐次确认与 ADMIN 模式静态分类/混合脚本拆分/降级在途收口。
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using Microsoft.Win32;

namespace Xiaosiyou {
    enum ShellKind {
        PowerShell = 0,
        GitBash = 1
    }

    enum CommandDispatchMode {
        SingleSegment = 0,
        StepByStepSegments = 1,
        HandToManual = 2
    }

    sealed class CommandDispatchPlan {
        public CommandDispatchMode Mode;
        public List<CommandSegment> Segments = new List<CommandSegment>();
        public string ManualReason;
    }

    sealed class ProcessRunResult {
        public ShellKind Shell;
        public string WorkingDirectory;
        public int ExitCode;
        public bool TimedOut;
        public bool Stopped;
        public bool UnknownOutcome;
        public string Output;

        public string SummaryLine() {
            string shellName = Shell == ShellKind.GitBash ? "Git Bash" : "PowerShell";
            string dir = String.IsNullOrEmpty(WorkingDirectory) ? "(未指定)" : WorkingDirectory;
            string state;
            if (TimedOut) state = "已超时 · 结果未知";
            else if (Stopped && UnknownOutcome) state = "已停止 · 结果未知";
            else if (Stopped) state = "已停止 · 退出码 " + ExitCode;
            else if (UnknownOutcome) state = "结果未知 · 退出码 " + ExitCode;
            else state = "退出码 " + ExitCode;
            return "解释器 " + shellName + " · 目录 " + dir + " · " + state;
        }
    }

    static partial class AssistantDesk {
        static partial void BackgroundOption(StackPanel panel, CheckBox box) { panel.Children.Add(box); }
    }

    partial class DeskJob {
        partial void RegisterCode() {
            if (!IsAdminEffective && String.IsNullOrEmpty(Record.Folder)) return;
            Tool("editor", "在 VS Code 中打开已有的文本代码文件 target", EditorFile);
            Tool("command", "运行单次非交互命令。target 可选 powershell（默认）或 bash/gitbash，支持 shell|工作目录 格式；value 为完整命令。仅限用户明确要求的编译、测试或脚本，不能代替其他工具。", Command);
        }

        Task<string> EditorFile(DeskStep step, CancellationToken token) {
            string path = ResolvePath(step.target, true, token);
            Require(!AssistantPrivacy.IsSensitiveFilePath(path), "禁止打开敏感凭据或密钥文件。");
            Require(File.Exists(path) && Plain(path), "请选择已有的代码或文本文件。");
            string code = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Microsoft VS Code\Code.exe");
            if (!File.Exists(code)) code = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Microsoft VS Code\Code.exe");
            Require(File.Exists(code), "未找到 VS Code，请手动选择编辑器窗口。");
            Check(token);
            Process.Start(new ProcessStartInfo(code, "--reuse-window \"" + path + "\"") { UseShellExecute = false });
            return Task.FromResult("已请求打开 " + step.target + "，请核对编辑器。");
        }

        static void ParseCommandTarget(string target, out ShellKind shell, out string requestedDir) {
            shell = ShellKind.PowerShell;
            requestedDir = "";
            string raw = (target ?? "").Trim();
            if (raw.Length == 0) return;

            int bar = raw.IndexOf('|');
            if (bar >= 0) {
                string left = raw.Substring(0, bar).Trim();
                requestedDir = raw.Substring(bar + 1).Trim();
                if (left.Length > 0) shell = ParseShellName(left);
                return;
            }

            ShellKind parsed;
            if (TryParseShellName(raw, out parsed)) {
                shell = parsed;
                return;
            }
            if (Path.IsPathRooted(raw)) {
                requestedDir = raw;
                return;
            }
            Require(false, "command 的 target 仅支持 powershell、bash/gitbash，或 shell|工作目录 格式。");
        }

        static bool TryParseShellName(string name, out ShellKind shell) {
            string lower = (name ?? "").Trim().ToLowerInvariant();
            if (lower == "powershell" || lower == "ps" || lower == "pwsh") {
                shell = ShellKind.PowerShell;
                return true;
            }
            if (lower == "bash" || lower == "gitbash" || lower == "git-bash" || lower == "git bash") {
                shell = ShellKind.GitBash;
                return true;
            }
            shell = ShellKind.PowerShell;
            return false;
        }

        static ShellKind ParseShellName(string name) {
            ShellKind shell;
            Require(TryParseShellName(name, out shell), "不支持的命令解释器：" + name);
            return shell;
        }

        string ResolveCommandDirectory(string requestedDir, CancellationToken token) {
            // 普通模式或已降级为普通：严格限定在工作目录内，缺目录时暂停要求补选。
            if (!IsAdminEffective) {
                if (String.IsNullOrEmpty(Record.Folder)) {
                    EnsureFolderScope("当前为普通模式，需要工作目录才能运行命令。", token);
                    Require(!String.IsNullOrEmpty(Record.Folder), "未设置工作目录。");
                }
                Require(Directory.Exists(Record.Folder), "工作目录不存在：" + Record.Folder);
                return Record.Folder;
            }

            // ADMIN 模式：优先使用显式指定目录或 Record.Folder，禁止在敏感系统/凭据目录执行。
            if (!String.IsNullOrWhiteSpace(requestedDir)) {
                string candidate;
                if (Path.IsPathRooted(requestedDir)) {
                    candidate = Path.GetFullPath(requestedDir);
                    EnsureNoReparsePoint(candidate);
                } else if (!String.IsNullOrEmpty(Record.Folder)) {
                    candidate = Inside(Record.Folder, requestedDir);
                } else {
                    Require(false, "未设置工作目录，请在 target 中使用完整绝对路径（如 bash|D:\\proj）。");
                    return null;
                }
                Require(!IsSensitiveSystemDirectory(candidate), "禁止在敏感系统或凭据目录下执行命令：" + candidate);
                Require(Directory.Exists(candidate), "指定的工作目录不存在：" + candidate);
                return candidate;
            }

            if (!String.IsNullOrEmpty(Record.Folder)) {
                Require(!IsSensitiveSystemDirectory(Record.Folder), "禁止在敏感系统或凭据目录下执行命令：" + Record.Folder);
                Require(Directory.Exists(Record.Folder), "工作目录不存在：" + Record.Folder);
                return Record.Folder;
            }

            string cwd = Directory.GetCurrentDirectory();
            if (!String.IsNullOrEmpty(cwd) && Directory.Exists(cwd) && !IsSensitiveSystemDirectory(cwd)) {
                return cwd;
            }
            Require(false, "请明确指定命令的工作目录（格式：shell|目录路径）或先选择工作目录。");
            return null;
        }

        async Task<ProcessRunResult> ExecuteTrackedCommand(string folder, string commandText, ShellKind shell, bool elevated, string purpose, CancellationToken token) {
            Check(token);
            // 使用 BeginCommandRun 获取专属 CTS：仅接管/终止/急停时取消，关闭 ADMIN 降级时允许已启动命令运行完。
            var cmdCts = BeginCommandRun();
            CommandRunning = true;
            ProcessRunResult result;
            try {
                CancellationToken cmdToken = cmdCts.Token;
                result = await Task.Run(() => elevated
                    ? TaskProcess.RunElevatedOnce(folder, commandText, shell, purpose, cmdToken)
                    : TaskProcess.ExecuteDetailed(folder, commandText, shell, cmdToken, 180000));
            } catch (Exception ex) {
                string safeMsg = AssistantPrivacy.SanitizeForLog(ex.GetBaseException().Message);
                if (!Ended) MarkUnknownOutcome("命令执行异常，无法确认已停止的外部工作，不会自动重试：" + safeMsg);
                throw;
            } finally {
                CommandRunning = false;
                EndCommandRun(cmdCts);
            }

            // 仅将脱敏摘要写入执行记录，绝不把原始输出或潜在机密写入 Record.Steps。
            AddSafeStep(result.SummaryLine());
            AssistantDesk.WriteRecord(Store, Record);

            // 用户拒绝/取消 UAC：明确记录并立即停止，绝不重试或绕过。
            if (elevated && result.ExitCode == -1223 && result.Stopped && !result.UnknownOutcome) {
                AddSafeStep("用户取消或拒绝单步 UAC 提权，停止当前任务");
                AssistantDesk.Reject(this);
                Check(token);
                throw new OperationCanceledException("用户已拒绝 UAC 提权。");
            }

            // 超时、强停或结果未知：标明无法确认已停止的外部工作，禁止自动重试。
            if (result.UnknownOutcome || result.TimedOut || result.Stopped) {
                string detail = "无法确认已停止的外部工作，不会自动重试。" + result.SummaryLine();
                MarkUnknownOutcome(detail);
                if (!Paused && !Ended) AssistantDesk.Help(this, detail);
                Check(token);
                throw new OperationCanceledException(detail);
            }

            Check(token);
            return result;
        }

        async Task<ProcessRunResult> ExecuteAdminAnalyzedCommand(string folder, string commandText, ShellKind shell, CommandAnalysis analysis, CancellationToken token) {
            string shellName = shell == ShellKind.GitBash ? "Git Bash" : "PowerShell";

            if (analysis == null || analysis.OverallSafety == CommandSafetyKind.UnverifiableManual) {
                string reason = (analysis == null || String.IsNullOrEmpty(analysis.Reason))
                    ? "包含动态求值、不可静态核实语法或高风险不确定行为。"
                    : analysis.Reason;
                AssistantDesk.Help(this, "该命令/脚本无法静态核实或安全拆分，请自行核对后手动执行：\n" + reason + "\n\n" + commandText);
                Check(token);
                throw new OperationCanceledException("需要用户手动执行命令。");
            }

            if (analysis.OverallSafety == CommandSafetyKind.RequiresElevation) {
                string purpose = String.IsNullOrEmpty(analysis.Reason) ? "执行需要管理员权限的单步操作" : analysis.Reason;
                string detail = "提权目的：" + purpose +
                    "\n解释器：" + shellName +
                    "\n工作目录：" + folder +
                    "\n\n完整命令：\n" + commandText +
                    "\n\n确认后将通过系统正常 Windows UAC 执行此单步命令，不常驻提权；若取消 UAC 将立即停止。";
                Confirm("单步管理员提权确认（Windows UAC）", detail, token);
                Check(token);
                AddSafeStep("已确认单步 UAC 提权 · " + shellName);
                AssistantDesk.WriteRecord(Store, Record);
                return await ExecuteTrackedCommand(folder, commandText, shell, true, purpose, token);
            }

            if (analysis.OverallSafety == CommandSafetyKind.RequiresImpactConfirm) {
                var action = new ImpactAction {
                    Kind = analysis.Impact,
                    Tool = "command",
                    Target = folder,
                    Content = commandText,
                    IntentKey = AssistantPolicy.NormalizeIntentKey(analysis.Impact, folder, commandText)
                };
                ConfirmImpact(action, token);
                Check(token);
                AddSafeStep("已确认高影响命令 · " + shellName);
                AssistantDesk.WriteRecord(Store, Record);
                return await ExecuteTrackedCommand(folder, commandText, shell, false, null, token);
            }

            // VerifiableNormal：ADMIN 模式下可直接自动执行。
            return await ExecuteTrackedCommand(folder, commandText, shell, false, null, token);
        }

        internal static CommandDispatchPlan PlanAdminCommandDispatch(CommandAnalysis analysis) {
            var plan = new CommandDispatchPlan();
            if (analysis == null || analysis.Segments == null || analysis.Segments.Count == 0) {
                plan.Mode = CommandDispatchMode.HandToManual;
                plan.ManualReason = (analysis == null || String.IsNullOrEmpty(analysis.Reason))
                    ? "命令为空或无法解析，请手动核实后执行。"
                    : analysis.Reason;
                return plan;
            }

            if (analysis.Segments.Count == 1) {
                if (analysis.OverallSafety == CommandSafetyKind.UnverifiableManual) {
                    plan.Mode = CommandDispatchMode.HandToManual;
                    plan.ManualReason = analysis.Reason;
                } else {
                    plan.Mode = CommandDispatchMode.SingleSegment;
                    plan.Segments.Add(analysis.Segments[0]);
                }
                return plan;
            }

            // 多段脚本仅当全部段落彼此独立时才逐段拆分处理，避免合并确认多个高影响动作；
            // 若存在逻辑耦合或状态依赖（如 ||、变量赋值、控制流、here-doc、子表达式）而无法独立安全拆分，交由人工处理。
            bool allIndependent = true;
            for (int i = 0; i < analysis.Segments.Count; i++) {
                if (!analysis.Segments[i].IsIndependent) {
                    allIndependent = false;
                    break;
                }
            }

            if (!allIndependent) {
                plan.Mode = CommandDispatchMode.HandToManual;
                plan.ManualReason = "多段脚本存在逻辑耦合或状态依赖，无法独立安全拆分与逐项确认，请手动核实后执行。";
                return plan;
            }

            plan.Mode = CommandDispatchMode.StepByStepSegments;
            plan.Segments.AddRange(analysis.Segments);
            return plan;
        }

        async Task<string> Command(DeskStep step, CancellationToken token) {
            Require(!String.IsNullOrWhiteSpace(step.value), "命令为空。");

            ShellKind shell;
            string requestedDir;
            ParseCommandTarget(step.target, out shell, out requestedDir);

            string shellName = shell == ShellKind.GitBash ? "Git Bash" : "PowerShell";
            if (shell == ShellKind.GitBash) {
                Require(!String.IsNullOrEmpty(TaskProcess.FindGitBash()), "未找到 Git Bash（bash.exe），请先安装 Git for Windows 或改用 PowerShell。");
            }

            string folder = ResolveCommandDirectory(requestedDir, token);
            Check(token);

            // 1. 普通模式或已降级为普通：完整保留原有逐次确认与输出发送前确认流程。
            if (!IsAdminEffective) {
                Confirm("运行 " + shellName + " · 仅本次",
                    folder + "\n工作目录不限制命令的访问范围。只批准完全理解的命令。\n\n" + step.value, token);
                Check(token);
                AddSafeStep("已确认运行 " + shellName + " 命令，结果待核对");
                AssistantDesk.WriteRecord(Store, Record);

                ProcessRunResult normalResult = await ExecuteTrackedCommand(folder, step.value, shell, false, null, token);
                string normalRaw = normalResult.SummaryLine() + "\n" + (normalResult.Output ?? "");
                return PrepareDataForModel(
                    normalRaw,
                    shellName + " 输出",
                    true,
                    "允许发送这段输出给文字模型？",
                    Text.Address().Host + "\n" + normalRaw,
                    token);
            }

            // 2. ADMIN 模式：先静态分类，再按单段/逐段独立拆分/不可安全拆分交人工分派；绝不把多个高影响动作合并为一次确认。
            string shellTag = shell == ShellKind.GitBash ? "bash" : "powershell";
            CommandAnalysis analysis = AssistantPolicy.AnalyzeCommand(step.value, shellTag);
            CommandDispatchPlan dispatch = PlanAdminCommandDispatch(analysis);

            if (dispatch.Mode == CommandDispatchMode.HandToManual) {
                string reason = String.IsNullOrEmpty(dispatch.ManualReason)
                    ? "包含动态求值、不可静态核实语法或状态耦合，无法独立安全拆分。"
                    : dispatch.ManualReason;
                AssistantDesk.Help(this, "该命令/脚本无法静态核实或安全拆分，请自行核对后手动执行：\n" + reason + "\n\n" + step.value);
                Check(token);
                throw new OperationCanceledException("需要用户手动执行命令。");
            }

            if (dispatch.Mode == CommandDispatchMode.StepByStepSegments) {
                var segments = dispatch.Segments;
                var combined = new StringBuilder();

                for (int idx = 0; idx < segments.Count; idx++) {
                    Check(token);
                    string segText = segments[idx].Script;
                    CommandAnalysis segAnalysis = AssistantPolicy.AnalyzeCommand(segText, shellTag);
                    if (segAnalysis == null || segAnalysis.Segments == null || segAnalysis.Segments.Count != 1 || !segAnalysis.Segments[0].IsIndependent) {
                        string remaining = String.Join("\n", segments.Skip(idx).Select(s => s.Script).ToArray());
                        AssistantDesk.Help(this, "混合脚本剩余部分无法独立安全拆分，请自行核对后手动执行：\n\n" + remaining);
                        Check(token);
                        throw new OperationCanceledException("需要用户手动执行剩余命令。");
                    }

                    if (segAnalysis.OverallSafety == CommandSafetyKind.UnverifiableManual) {
                        string remaining = String.Join("\n", segments.Skip(idx).Select(s => s.Script).ToArray());
                        string reason = String.IsNullOrEmpty(segAnalysis.Reason) ? "包含无法静态核实的命令或项目脚本委托。" : segAnalysis.Reason;
                        AssistantDesk.Help(this, "混合脚本剩余部分无法静态核实，请自行核对后手动执行：\n" + reason + "\n\n" + remaining);
                        Check(token);
                        throw new OperationCanceledException("需要用户手动执行剩余命令。");
                    }

                    ProcessRunResult segResult;
                    if (!IsAdminEffective) {
                        // 运行中已降级为普通流程：高影响与提权段仍逐项走专属确认，普通段逐项走普通确认。
                        if (segAnalysis.OverallSafety == CommandSafetyKind.RequiresImpactConfirm ||
                            segAnalysis.OverallSafety == CommandSafetyKind.RequiresElevation) {
                            segResult = await ExecuteAdminAnalyzedCommand(folder, segText, shell, segAnalysis, token);
                        } else {
                            Confirm("当前已退出 ADMIN · 确认运行剩余 " + shellName + " 命令（第 " + (idx + 1) + "/" + segments.Count + " 项）",
                                folder + "\n工作目录不限制命令的访问范围。只批准完全理解的命令。\n\n" + segText, token);
                            Check(token);
                            AddSafeStep("降级后确认运行剩余 " + shellName + " 命令，结果待核对");
                            AssistantDesk.WriteRecord(Store, Record);
                            segResult = await ExecuteTrackedCommand(folder, segText, shell, false, null, token);
                        }
                    } else {
                        segResult = await ExecuteAdminAnalyzedCommand(folder, segText, shell, segAnalysis, token);
                    }

                    if (combined.Length > 0) combined.AppendLine();
                    combined.AppendLine(segResult.SummaryLine());
                    if (!String.IsNullOrEmpty(segResult.Output)) combined.AppendLine(segResult.Output);

                    if (segResult.ExitCode != 0) {
                        string earlyRaw = combined.ToString();
                        return PrepareDataForModel(
                            earlyRaw,
                            shellName + " 输出",
                            true,
                            "允许发送这段输出给文字模型？",
                            Text.Address().Host + "\n" + earlyRaw,
                            token);
                    }
                }

                string splitRaw = combined.ToString();
                // 统一经过隐私检查与实时授权复核（若在途关闭了 ADMIN，此处将自动转为普通确认后再发送输出）。
                return PrepareDataForModel(
                    splitRaw,
                    shellName + " 输出",
                    true,
                    "允许发送这段输出给文字模型？",
                    Text.Address().Host + "\n" + splitRaw,
                    token);
            }

            ProcessRunResult adminResult = await ExecuteAdminAnalyzedCommand(folder, step.value, shell, analysis, token);
            string adminRaw = adminResult.SummaryLine() + "\n" + (adminResult.Output ?? "");
            // 命令执行完毕后复核实时授权与敏感信息：若在途降级为普通，则恢复输出发送前人工确认。
            return PrepareDataForModel(
                adminRaw,
                shellName + " 输出",
                true,
                "允许发送这段输出给文字模型？",
                Text.Address().Host + "\n" + adminRaw,
                token);
        }
    }

    static class TaskProcess {
        [DllImport("kernel32.dll")] static extern IntPtr CreateJobObject(IntPtr attrs, string name);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);
        [DllImport("kernel32.dll")] static extern bool TerminateJobObject(IntPtr job, uint code);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

        const int MaxOutputChars = 9000;
        const int ErrorCancelled = 1223;

        // 保留原有签名供回归测试与普通调用方兼容使用。
        public static string Execute(string folder, string command, CancellationToken token) {
            ProcessRunResult res = ExecuteDetailed(folder, command, ShellKind.PowerShell, token, 180000);
            if (res.TimedOut) throw new TimeoutException("命令超过 3 分钟。");
            if (res.Stopped || token.IsCancellationRequested) throw new OperationCanceledException(token);
            return "命令退出码 " + res.ExitCode + "\n" + (res.Output ?? "");
        }

        // 按标准安装目录、GitForWindows 注册表项与 PATH（排除 System32 WSL stub）查找 Git Bash。
        public static string FindGitBash() {
            var candidates = new List<string>();
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

            AddGitCandidates(candidates, String.IsNullOrEmpty(pf) ? null : Path.Combine(pf, "Git"));
            AddGitCandidates(candidates, String.IsNullOrEmpty(pf86) ? null : Path.Combine(pf86, "Git"));
            AddGitCandidates(candidates, String.IsNullOrEmpty(localApp) ? null : Path.Combine(localApp, @"Programs\Git"));

            AddGitCandidates(candidates, ReadGitInstallPath(Registry.LocalMachine, @"SOFTWARE\GitForWindows"));
            AddGitCandidates(candidates, ReadGitInstallPath(Registry.LocalMachine, @"SOFTWARE\WOW6432Node\GitForWindows"));
            AddGitCandidates(candidates, ReadGitInstallPath(Registry.CurrentUser, @"SOFTWARE\GitForWindows"));

            for (int i = 0; i < candidates.Count; i++) {
                if (IsValidGitBash(candidates[i])) return candidates[i];
            }

            string pathEnv = Environment.GetEnvironmentVariable("PATH");
            if (!String.IsNullOrEmpty(pathEnv)) {
                string[] dirs = pathEnv.Split(';');
                for (int i = 0; i < dirs.Length; i++) {
                    string dir = dirs[i].Trim().Trim('"');
                    if (dir.Length == 0) continue;
                    try {
                        string candidate = Path.Combine(dir, "bash.exe");
                        if (IsValidGitBash(candidate)) return candidate;
                    } catch (Exception) { }
                }
            }
            return null;
        }

        static void AddGitCandidates(List<string> list, string root) {
            if (String.IsNullOrWhiteSpace(root)) return;
            try {
                list.Add(Path.Combine(root, @"bin\bash.exe"));
                list.Add(Path.Combine(root, @"usr\bin\bash.exe"));
            } catch (Exception) { }
        }

        static string ReadGitInstallPath(RegistryKey hive, string subKey) {
            try {
                using (RegistryKey key = hive.OpenSubKey(subKey)) {
                    if (key == null) return null;
                    object val = key.GetValue("InstallPath");
                    return val == null ? null : val.ToString();
                }
            } catch (Exception) {
                return null;
            }
        }

        static bool IsValidGitBash(string path) {
            if (String.IsNullOrWhiteSpace(path)) return false;
            try {
                if (!File.Exists(path)) return false;
                string full = Path.GetFullPath(path);
                // 排除 Windows System32/SysWOW64/Sysnative/WindowsApps 下的 WSL bash.exe stub。
                string winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\');
                if (!String.IsNullOrEmpty(winDir) && full.StartsWith(winDir + "\\", StringComparison.OrdinalIgnoreCase)) {
                    return false;
                }
                if (full.IndexOf("\\WindowsApps\\", StringComparison.OrdinalIgnoreCase) >= 0) {
                    return false;
                }
                return true;
            } catch (Exception) {
                return false;
            }
        }

        public static ProcessRunResult ExecuteDetailed(string folder, string command, ShellKind shell, CancellationToken token, int timeoutMs = 180000) {
            if (String.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) {
                throw new DirectoryNotFoundException("工作目录不存在：" + folder);
            }
            if (command == null) command = "";
            if (timeoutMs <= 0) timeoutMs = 180000;

            if (token.IsCancellationRequested) {
                return new ProcessRunResult {
                    Shell = shell,
                    WorkingDirectory = folder,
                    ExitCode = -1,
                    Stopped = true,
                    UnknownOutcome = false,
                    Output = ""
                };
            }

            ProcessStartInfo start;
            string payload;
            if (shell == ShellKind.GitBash) {
                string bash = FindGitBash();
                if (String.IsNullOrEmpty(bash)) {
                    throw new InvalidOperationException("未找到 Git Bash（bash.exe），请先安装 Git for Windows 或改用 PowerShell。");
                }
                start = new ProcessStartInfo {
                    FileName = bash,
                    Arguments = "--noprofile --norc -s",
                    WorkingDirectory = folder,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };
                start.EnvironmentVariables["LANG"] = "zh_CN.UTF-8";
                start.EnvironmentVariables["LC_ALL"] = "C.UTF-8";
                start.EnvironmentVariables["MSYS_NO_PATHCONV"] = "1";
                payload = command.Replace("\r\n", "\n");
            } else {
                start = new ProcessStartInfo {
                    FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                    Arguments = "-NoLogo -NoProfile -NonInteractive -Command \"[Console]::OutputEncoding=[Text.Encoding]::UTF8; " +
                        "$reader=[IO.StreamReader]::new([Console]::OpenStandardInput(),[Text.Encoding]::UTF8); " +
                        "& ([ScriptBlock]::Create($reader.ReadToEnd())); if (!$?) { exit 1 }\"",
                    WorkingDirectory = folder,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardInput = true,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };
                payload = command;
            }

            var output = new StringBuilder();
            DataReceivedEventHandler collect = delegate(object sender, DataReceivedEventArgs args) {
                if (args.Data != null) lock (output) {
                    if (output.Length < MaxOutputChars) {
                        output.AppendLine(args.Data.Substring(0, Math.Min(MaxOutputChars - output.Length, args.Data.Length)));
                    }
                }
            };

            IntPtr group = CreateJobObject(IntPtr.Zero, null);
            if (group == IntPtr.Zero) throw new InvalidOperationException("无法建立任务进程组。");
            bool started = false;
            try {
                using (var process = new Process { StartInfo = start }) {
                    process.OutputDataReceived += collect;
                    process.ErrorDataReceived += collect;
                    if (token.IsCancellationRequested) {
                        return new ProcessRunResult {
                            Shell = shell,
                            WorkingDirectory = folder,
                            ExitCode = -1,
                            Stopped = true,
                            UnknownOutcome = false,
                            Output = ""
                        };
                    }

                    process.Start();
                    if (!AssignProcessToJobObject(group, process.Handle)) {
                        try { process.StandardInput.Close(); } catch (Exception) { }
                        try { process.Kill(); } catch (Exception) { }
                        throw new InvalidOperationException("未能跟踪进程，未发送命令。");
                    }
                    started = true;

                    using (token.Register(delegate { TerminateJobObject(group, 1); })) {
                        process.BeginOutputReadLine();
                        process.BeginErrorReadLine();
                        if (token.IsCancellationRequested) {
                            TerminateJobObject(group, 1);
                            try { process.WaitForExit(3000); } catch (Exception) { }
                            return new ProcessRunResult {
                                Shell = shell,
                                WorkingDirectory = folder,
                                ExitCode = -1,
                                Stopped = true,
                                UnknownOutcome = false,
                                Output = SnapshotOutput(output)
                            };
                        }

                        // 用显式 UTF-8（无 BOM）写入整段脚本，确保中文路径与中文输出一致。
                        byte[] bytes = new UTF8Encoding(false).GetBytes(payload);
                        process.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                        process.StandardInput.Close();

                        if (!process.WaitForExit(timeoutMs)) {
                            TerminateJobObject(group, 1);
                            try { process.WaitForExit(3000); } catch (Exception) { }
                            return new ProcessRunResult {
                                Shell = shell,
                                WorkingDirectory = folder,
                                ExitCode = -1,
                                TimedOut = true,
                                Stopped = true,
                                UnknownOutcome = true,
                                Output = SnapshotOutput(output)
                            };
                        }

                        if (token.IsCancellationRequested) {
                            TerminateJobObject(group, 1);
                            try { process.WaitForExit(3000); } catch (Exception) { }
                            return new ProcessRunResult {
                                Shell = shell,
                                WorkingDirectory = folder,
                                ExitCode = -1,
                                Stopped = true,
                                UnknownOutcome = true,
                                Output = SnapshotOutput(output)
                            };
                        }

                        TerminateJobObject(group, 1);
                        process.WaitForExit();
                        return new ProcessRunResult {
                            Shell = shell,
                            WorkingDirectory = folder,
                            ExitCode = process.ExitCode,
                            TimedOut = false,
                            Stopped = false,
                            UnknownOutcome = false,
                            Output = SnapshotOutput(output)
                        };
                    }
                }
            } catch (Exception ex) {
                TerminateJobObject(group, 1);
                if (started) {
                    return new ProcessRunResult {
                        Shell = shell,
                        WorkingDirectory = folder,
                        ExitCode = -1,
                        Stopped = true,
                        UnknownOutcome = true,
                        Output = SnapshotOutput(output) + (output.Length > 0 ? "\n" : "") + ex.Message
                    };
                }
                throw;
            } finally {
                TerminateJobObject(group, 1);
                CloseHandle(group);
            }
        }

        // 仅在用户明确确认单步提权后调用：通过正常 Windows UAC 执行单步脚本，绝不绕过、不常驻。
        public static ProcessRunResult RunElevatedOnce(string folder, string command, ShellKind shell, string purpose, CancellationToken token) {
            if (String.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) {
                throw new DirectoryNotFoundException("工作目录不存在：" + folder);
            }
            if (command == null) command = "";
            if (token.IsCancellationRequested) {
                return new ProcessRunResult {
                    Shell = shell,
                    WorkingDirectory = folder,
                    ExitCode = -1,
                    Stopped = true,
                    UnknownOutcome = false,
                    Output = ""
                };
            }

            string tempDir = Path.Combine(Path.GetTempPath(), "xiaosiyou-uac-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            string logPath = Path.Combine(tempDir, "output.log");
            bool shouldCleanup = true;

            try {
                ProcessStartInfo start;
                if (shell == ShellKind.GitBash) {
                    string bash = FindGitBash();
                    if (String.IsNullOrEmpty(bash)) {
                        throw new InvalidOperationException("未找到 Git Bash（bash.exe），无法执行提权命令。");
                    }
                    string payloadPath = Path.Combine(tempDir, "payload.sh");
                    string wrapperPath = Path.Combine(tempDir, "run.sh");
                    File.WriteAllText(payloadPath, command.Replace("\r\n", "\n"), new UTF8Encoding(false));
                    string wrapper = "export LANG=zh_CN.UTF-8\n" +
                        "export LC_ALL=C.UTF-8\n" +
                        "export MSYS_NO_PATHCONV=1\n" +
                        "cd '" + EscapeSingleQuoteBash(folder) + "' || exit 1\n" +
                        "bash --noprofile --norc '" + EscapeSingleQuoteBash(payloadPath) + "' > '" + EscapeSingleQuoteBash(logPath) + "' 2>&1\n" +
                        "exit $?\n";
                    File.WriteAllText(wrapperPath, wrapper, new UTF8Encoding(false));
                    start = new ProcessStartInfo {
                        FileName = bash,
                        Arguments = "--noprofile --norc \"" + wrapperPath + "\"",
                        WorkingDirectory = folder,
                        UseShellExecute = true,
                        Verb = "runas",
                        WindowStyle = ProcessWindowStyle.Hidden
                    };
                } else {
                    string payloadPath = Path.Combine(tempDir, "payload.ps1");
                    string wrapperPath = Path.Combine(tempDir, "run.ps1");
                    // PowerShell 5.1 读取脚本文件需要 UTF-8 BOM 才能正确识别中文。
                    string payloadBody = "Set-Location -LiteralPath '" + EscapeSingleQuotePs(folder) + "'\r\n" + command;
                    File.WriteAllText(payloadPath, payloadBody, new UTF8Encoding(true));
                    string wrapper = "[Console]::OutputEncoding = [Text.Encoding]::UTF8\r\n" +
                        "$OutputEncoding = [Text.Encoding]::UTF8\r\n" +
                        "$__code = 0\r\n" +
                        "try {\r\n" +
                        "    & '" + EscapeSingleQuotePs(payloadPath) + "' *>&1 | Out-File -FilePath '" + EscapeSingleQuotePs(logPath) + "' -Encoding utf8\r\n" +
                        "    if ($LASTEXITCODE -ne $null -and $LASTEXITCODE -ne 0) { $__code = $LASTEXITCODE }\r\n" +
                        "    elseif (!$?) { $__code = 1 }\r\n" +
                        "} catch {\r\n" +
                        "    $_ | Out-File -FilePath '" + EscapeSingleQuotePs(logPath) + "' -Append -Encoding utf8\r\n" +
                        "    $__code = 1\r\n" +
                        "}\r\n" +
                        "exit $__code\r\n";
                    File.WriteAllText(wrapperPath, wrapper, new UTF8Encoding(true));
                    start = new ProcessStartInfo {
                        FileName = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                        Arguments = "-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File \"" + wrapperPath + "\"",
                        WorkingDirectory = folder,
                        UseShellExecute = true,
                        Verb = "runas",
                        WindowStyle = ProcessWindowStyle.Hidden
                    };
                }

                Process process;
                try {
                    process = Process.Start(start);
                } catch (Win32Exception ex) {
                    if (ex.NativeErrorCode == ErrorCancelled) {
                        return new ProcessRunResult {
                            Shell = shell,
                            WorkingDirectory = folder,
                            ExitCode = -ErrorCancelled,
                            Stopped = true,
                            UnknownOutcome = false,
                            Output = "用户已取消或拒绝 Windows UAC 提权。"
                        };
                    }
                    throw;
                }

                if (process == null) {
                    return new ProcessRunResult {
                        Shell = shell,
                        WorkingDirectory = folder,
                        ExitCode = -1,
                        Stopped = true,
                        UnknownOutcome = true,
                        Output = "已发起 UAC 提权但未获取到进程句柄，无法确认外部工作状态。"
                    };
                }

                using (process) {
                    var watch = Stopwatch.StartNew();
                    while (!process.WaitForExit(200)) {
                        if (token.IsCancellationRequested) {
                            shouldCleanup = false;
                            return new ProcessRunResult {
                                Shell = shell,
                                WorkingDirectory = folder,
                                ExitCode = -1,
                                Stopped = true,
                                UnknownOutcome = true,
                                Output = "单步 UAC 提权命令已启动，任务中断后无法确认已停止的外部工作。"
                            };
                        }
                        if (watch.ElapsedMilliseconds >= 180000) {
                            shouldCleanup = false;
                            return new ProcessRunResult {
                                Shell = shell,
                                WorkingDirectory = folder,
                                ExitCode = -1,
                                TimedOut = true,
                                Stopped = true,
                                UnknownOutcome = true,
                                Output = "单步 UAC 提权命令超过 3 分钟，无法确认外部工作状态。"
                            };
                        }
                    }

                    string captured = "";
                    bool capturedOk = false;
                    try {
                        if (File.Exists(logPath)) {
                            captured = File.ReadAllText(logPath, Encoding.UTF8);
                            if (captured.Length > MaxOutputChars) captured = captured.Substring(0, MaxOutputChars);
                            capturedOk = true;
                        }
                    } catch (Exception) {
                        capturedOk = false;
                    }

                    return new ProcessRunResult {
                        Shell = shell,
                        WorkingDirectory = folder,
                        ExitCode = process.ExitCode,
                        TimedOut = false,
                        Stopped = false,
                        UnknownOutcome = !capturedOk,
                        Output = capturedOk ? captured : "提权命令已退出但未能捕获完整输出，请人工核对实际结果。"
                    };
                }
            } finally {
                if (shouldCleanup) {
                    try {
                        if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
                    } catch (Exception) { }
                }
            }
        }

        static string SnapshotOutput(StringBuilder output) {
            lock (output) {
                return output.ToString();
            }
        }

        static string EscapeSingleQuotePs(string text) {
            return (text ?? "").Replace("'", "''");
        }

        static string EscapeSingleQuoteBash(string text) {
            return (text ?? "").Replace("'", "'\\''");
        }
    }
}
