// 桌宠专注免打扰接线：统一收纳专注期间的后台回复与任务成功报告，退出时自动解绑清理。
using System;

namespace Xiaosiyou {
    partial class Pet {
        FocusInbox inbox;
        Func<DeskJob, Action, bool> assistantDeferHandler;
        Action<Conversation> conversationRemovedHandler;
        Action<Conversation> conversationViewedHandler;

        internal int InboxCount {
            get { return inbox != null ? inbox.Count : 0; }
        }

        internal string InboxSummaryHint() {
            int n = InboxCount;
            if (n <= 0) return "";
            return "专注期间收纳了 " + n + " 条未读结果，点旁边「未读」标记即可查看。";
        }

        // 由主负责人在构造 focus 与 chat 之后调用一次；内部完成助手回调绑定与退出清理。
        internal void InitInbox() {
            if (inbox != null) return;
            inbox = new FocusInbox(this);

            assistantDeferHandler = delegate(DeskJob job, Action openReport) {
                if (inbox == null || focus == null || !focus.Focusing || job == null || job.Record == null || openReport == null) return false;
                if (!String.Equals(job.Record.State, "已结束", StringComparison.Ordinal)) return false;
                inbox.AddTaskReport(job.Record.Id, job.Record.Goal, openReport);
                return true;
            };
            AssistantDesk.DeferResultHandler = assistantDeferHandler;

            conversationRemovedHandler = delegate(Conversation removedConv) {
                if (inbox != null) inbox.RemoveByTag(removedConv);
            };
            conversationViewedHandler = delegate(Conversation viewedConv) {
                if (inbox != null) inbox.RemoveByTag(viewedConv);
            };
            if (chat != null) {
                chat.ConversationRemoved += conversationRemovedHandler;
                chat.ConversationViewed += conversationViewedHandler;
            }

            Closed += delegate {
                if (AssistantDesk.DeferResultHandler == assistantDeferHandler) {
                    AssistantDesk.DeferResultHandler = null;
                }
                if (chat != null) {
                    if (conversationRemovedHandler != null) chat.ConversationRemoved -= conversationRemovedHandler;
                    if (conversationViewedHandler != null) chat.ConversationViewed -= conversationViewedHandler;
                }
                if (inbox != null) {
                    inbox.Close();
                    inbox = null;
                }
            };
        }

        // 在 chat.BackgroundReplyReady 顶部调用；专注期间收纳到未读标记并返回 true，跳过气泡与提示音。
        internal bool TryDeferReply(Conversation conv) {
            if (conv == null || inbox == null || focus == null || !focus.Focusing) return false;
            inbox.AddReply(conv, delegate { return conv.ToString(); }, delegate {
                if (chat == null || !chat.HasConversation(conv)) return;
                if (chat.IsDetached(conv)) {
                    chat.OpenConversation(conv);
                } else {
                    ShowChat();
                    chat.OpenConversation(conv);
                }
            });
            return true;
        }
    }
}
