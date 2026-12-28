// 管理每段对话独立的纯内存 ADMIN 授权状态、代际失效与开启说明，不落盘持久化。
using System;
using System.Collections.Generic;
using System.Text;

namespace Xiaosiyou {
    enum JobAuthMode {
        Normal = 0,
        Admin = 1,
        DowngradedToNormal = 2
    }

    sealed class AdminGrant {
        public readonly string ConversationId;
        public readonly long GrantId;
        public readonly DateTime GrantedAtUtc;

        public AdminGrant(string conversationId, long grantId) {
            ConversationId = conversationId;
            GrantId = grantId;
            GrantedAtUtc = DateTime.UtcNow;
        }

        public bool IsValid {
            get {
                return GrantId > 0 && AdminSessions.IsGrantValid(ConversationId, GrantId);
            }
        }
    }

    static class AdminSessions {
        static readonly object sync = new object();
        // 仅保存在进程内存中，绝不写入磁盘或任何配置文件。
        static readonly Dictionary<string, long> grants = new Dictionary<string, long>(StringComparer.Ordinal);
        static long nextGrantId = 0;
        static long globalEpoch = 1;

        // 单对话状态变化传 conversationId；全部清除时传 null。
        public static event Action<string> Changed;

        public static long CurrentEpoch {
            get {
                lock (sync) {
                    return globalEpoch;
                }
            }
        }

        public static bool IsEnabled(string conversationId) {
            if (String.IsNullOrWhiteSpace(conversationId)) return false;
            lock (sync) {
                return grants.ContainsKey(conversationId);
            }
        }

        public static long CurrentGrantId(string conversationId) {
            if (String.IsNullOrWhiteSpace(conversationId)) return 0;
            lock (sync) {
                long id;
                return grants.TryGetValue(conversationId, out id) ? id : 0;
            }
        }

        public static bool IsGrantValid(string conversationId, long grantId) {
            if (grantId <= 0 || String.IsNullOrWhiteSpace(conversationId)) return false;
            lock (sync) {
                long current;
                return grants.TryGetValue(conversationId, out current) && current == grantId;
            }
        }

        public static AdminGrant Enable(string conversationId) {
            if (String.IsNullOrWhiteSpace(conversationId))
                throw new ArgumentException("对话标识不能为空。", "conversationId");

            AdminGrant grant;
            lock (sync) {
                // 每次开启分配严格递增的新 GrantId，确保关闭后重开不会复活旧授权。
                nextGrantId++;
                long id = nextGrantId;
                grants[conversationId] = id;
                grant = new AdminGrant(conversationId, id);
            }
            RaiseChanged(conversationId);
            return grant;
        }

        public static bool Disable(string conversationId) {
            if (String.IsNullOrWhiteSpace(conversationId)) return false;
            bool removed;
            lock (sync) {
                removed = grants.Remove(conversationId);
            }
            if (removed) RaiseChanged(conversationId);
            return removed;
        }

        public static void ClearConversation(string conversationId) {
            if (String.IsNullOrWhiteSpace(conversationId)) return;
            lock (sync) {
                grants.Remove(conversationId);
            }
            // 删除对话时总是通知订阅者，由调用方负责降级相关任务与刷新界面。
            RaiseChanged(conversationId);
        }

        public static void ClearAll(bool bumpEpoch) {
            lock (sync) {
                grants.Clear();
                if (bumpEpoch) globalEpoch++;
            }
            RaiseChanged(null);
        }

        public static AdminGrant CaptureGrant(string conversationId) {
            if (String.IsNullOrWhiteSpace(conversationId)) return null;
            lock (sync) {
                long id;
                if (!grants.TryGetValue(conversationId, out id) || id <= 0) return null;
                return new AdminGrant(conversationId, id);
            }
        }

        public static bool IsCallbackValid(long capturedEpoch, bool stopped, bool jobEnded) {
            return capturedEpoch == CurrentEpoch && !stopped && !jobEnded;
        }

        public static string[] ActiveConversationIds() {
            lock (sync) {
                string[] snapshot = new string[grants.Count];
                grants.Keys.CopyTo(snapshot, 0);
                return snapshot;
            }
        }

        public static string BuildDisclosureText(LocalChat store, string closeAdminShortcut, string emergencyShortcut) {
            string closeKey = String.IsNullOrWhiteSpace(closeAdminShortcut) ? "Ctrl + Alt + D" : closeAdminShortcut.Trim();
            string stopKey = String.IsNullOrWhiteSpace(emergencyShortcut) ? "Ctrl + Alt + Esc" : emergencyShortcut.Trim();

            Endpoint textEndpoint = (store != null && store.Settings != null) ? store.Settings.Text : null;
            Endpoint visionEndpoint = (store != null && store.Settings != null) ? store.Settings.Vision : null;

            var sb = new StringBuilder();
            sb.AppendLine("开启本对话的 ADMIN 授权后，将按以下规则运行：");
            sb.AppendLine();
            sb.AppendLine("一、权限范围");
            sb.AppendLine("• 仅对本对话开启后新入队的桌面任务生效，授权状态仅保存在内存中、不落盘，退出程序后自动清空。");
            sb.AppendLine("• 不影响普通聊天、纯后台文字分析，也不会波及其他对话。");
            sb.AppendLine("• 可自主发现并打开本机应用、跨窗口操作、访问任务中明确指定的跨目录用户文件，以及自动执行可验证的普通 PowerShell / Git Bash 命令。");
            sb.AppendLine("• 执行期间会自动发送任务相关的窗口文字、文件片段、命令输出与目标窗口截图到当前已配置模型（涉及密码、密钥、验证码及登录/支付界面时将拦截或暂停）。");
            sb.AppendLine();
            sb.AppendLine("二、当前已配置模型");
            sb.AppendLine("• 文字模型：" + DescribeEndpoint(textEndpoint, true));
            sb.AppendLine("• 视觉模型：" + DescribeEndpoint(visionEndpoint, false));
            sb.AppendLine();
            sb.AppendLine("三、仍需逐次人工确认的操作");
            sb.AppendLine("• 即使处于 ADMIN 模式，以下四类高影响操作仍必须逐次由你确认：");
            sb.AppendLine("  1) 外发消息或文件");
            sb.AppendLine("  2) 公开发布内容");
            sb.AppendLine("  3) 永久删除文件或数据");
            sb.AppendLine("  4) 付款与资金操作");
            sb.AppendLine("• 若操作需要 Windows 管理员提权，将通过系统正常 UAC 弹窗由你亲自确认。");
            sb.AppendLine();
            sb.AppendLine("四、随时关闭与急停");
            sb.AppendLine("• 关闭当前对话 ADMIN：" + closeKey);
            sb.AppendLine("• 全局急停（立即中止并撤销所有授权）：" + stopKey);
            sb.Append("• 关闭 ADMIN 后，本对话当前执行中及排队中的任务将永久降级为普通流程。");
            return sb.ToString();
        }

        static string DescribeEndpoint(Endpoint endpoint, bool isText) {
            if (endpoint == null) return isText ? "未配置" : "未配置（不会自动发送截图）";
            string rawUrl = (endpoint.BaseUrl ?? "").Trim();
            string model = (endpoint.Model ?? "").Trim();
            if (rawUrl.Length == 0 && model.Length == 0) {
                return isText ? "未配置" : "未配置（不会自动发送截图）";
            }

            string hostDisplay = SafeHostDisplay(rawUrl);
            string modelDisplay = model.Length == 0 ? "未填写模型" : model;
            if (isText) {
                return hostDisplay + " / " + modelDisplay;
            }
            return "已配置（" + hostDisplay + " / " + modelDisplay + "）";
        }

        static string SafeHostDisplay(string rawUrl) {
            if (String.IsNullOrWhiteSpace(rawUrl)) return "未填写地址";
            Uri uri;
            if (Uri.TryCreate(rawUrl, UriKind.Absolute, out uri) && !String.IsNullOrEmpty(uri.Host)) {
                return uri.IsDefaultPort ? uri.Host : (uri.Host + ":" + uri.Port);
            }
            // 地址无法解析为标准 URI 时优雅降级显示配置文本，并剥离可能存在的查询参数或用户信息。
            string fallback = rawUrl;
            int queryIndex = fallback.IndexOf('?');
            if (queryIndex >= 0) fallback = fallback.Substring(0, queryIndex);
            int atIndex = fallback.IndexOf('@');
            if (atIndex >= 0 && atIndex + 1 < fallback.Length) fallback = fallback.Substring(atIndex + 1);
            return String.IsNullOrWhiteSpace(fallback) ? "地址配置无效" : fallback.Trim();
        }

        static void RaiseChanged(string conversationId) {
            Action<string> handler = Changed;
            if (handler != null) handler(conversationId);
        }
    }
}
