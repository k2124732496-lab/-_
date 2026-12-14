// 流式回复、消息发送与取消。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace Xiaosiyou {
    partial class ChatWindow {
        void EnsureStreamCard() {
            if (streamCard != null) return;
            StopThinking();
            if (showingWelcome) {
                turns.Children.Clear();
                fullAvatars.Clear();
                portraitGlow = null;
                showingWelcome = false;
            }

            var row = new Grid {
                Margin = new Thickness(0, 0, 36, 14),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var badge = Theme.AvatarBadge(30, Theme.AvatarHead);
            badge.VerticalAlignment = VerticalAlignment.Top;
            badge.Margin = new Thickness(0, 2, 10, 0);
            var img = badge.Child as Image;
            if (img != null) headAvatars.Add(img);
            Grid.SetColumn(badge, 0);
            row.Children.Add(badge);

            var cardStack = new StackPanel { MaxWidth = 520 };

            streamReasonBox = new Border {
                Background = Theme.Paper,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 0, 8),
                Visibility = Visibility.Collapsed
            };
            var reasonStack = new StackPanel();
            streamReasonExpanded = false;
            streamReasonHeader = new TextBlock {
                Text = "思考过程 ▸",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = Theme.Muted,
                Cursor = Cursors.Hand
            };
            streamReasonText = new TextBlock {
                FontSize = 12.5,
                Foreground = Theme.Muted,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 19,
                Margin = new Thickness(0, 5, 0, 0)
            };
            var reasonScroll = new ScrollViewer {
                Content = streamReasonText,
                MaxHeight = 140,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Visibility = Visibility.Collapsed
            };
            streamReasonHeader.MouseLeftButtonDown += delegate {
                streamReasonExpanded = !streamReasonExpanded;
                streamReasonHeader.Text = streamReasonExpanded ? "思考过程 ▾" : "思考过程 ▸";
                reasonScroll.Visibility = streamReasonExpanded ? Visibility.Visible : Visibility.Collapsed;
            };
            reasonStack.Children.Add(streamReasonHeader);
            reasonStack.Children.Add(reasonScroll);
            streamReasonBox.Child = reasonStack;
            cardStack.Children.Add(streamReasonBox);

            streamBodyText = new TextBlock {
                Text = "",
                TextWrapping = TextWrapping.Wrap,
                FontSize = 14,
                FontFamily = Theme.UiFont,
                Foreground = Theme.Ink,
                LineHeight = 22
            };
            cardStack.Children.Add(streamBodyText);

            var card = new Border {
                Background = Theme.Surface,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4, 14, 14, 14),
                Padding = new Thickness(14, 10, 14, 10),
                Child = cardStack
            };
            Grid.SetColumn(card, 1);
            row.Children.Add(card);

            streamCard = new Border { Child = row };
            AmbientEffects.AnimateFadeSlideIn(streamCard, 8, 0.20, 0);
            turns.Children.Add(streamCard);
            if (ShouldStickToBottom()) scroll.ScrollToEnd();

            if (streamFlushTimer == null) {
                streamFlushTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(45) };
                streamFlushTimer.Tick += delegate {
                    streamFlushTimer.Stop();
                    if (streamDirty) FlushStreamUi();
                };
            }
        }

        void OnStreamReasoningDelta(string delta) {
            if (!Dispatcher.CheckAccess()) {
                Dispatcher.BeginInvoke(new Action<string>(OnStreamReasoningDelta), delta);
                return;
            }
            if (!busy || removed || String.IsNullOrEmpty(delta)) return;
            if (thinkWatch == null) thinkWatch = Stopwatch.StartNew();
            EnsureStreamCard();
            streamReasonBuf.Append(delta);
            streamDirty = true;
            if (!streamFlushTimer.IsEnabled) streamFlushTimer.Start();
        }

        void OnStreamContentDelta(string delta) {
            if (!Dispatcher.CheckAccess()) {
                Dispatcher.BeginInvoke(new Action<string>(OnStreamContentDelta), delta);
                return;
            }
            if (!busy || removed || String.IsNullOrEmpty(delta)) return;
            if (thinkWatch != null && thinkWatch.IsRunning) thinkWatch.Stop();
            EnsureStreamCard();
            streamContentBuf.Append(delta);
            streamDirty = true;
            if (!streamFlushTimer.IsEnabled) streamFlushTimer.Start();
        }

        void FlushStreamUi() {
            streamDirty = false;
            if (streamCard == null) return;
            bool stick = ShouldStickToBottom();

            if (streamReasonBuf.Length > 0) {
                streamReasonBox.Visibility = Visibility.Visible;
                streamReasonText.Text = streamReasonBuf.ToString();
            }

            string raw = streamContentBuf.ToString();
            string display = raw;
            if (raw.Length > 0 && (raw[0] == '[' || raw[0] == '【')) {
                int closeIdx = raw.IndexOfAny(new char[] { ']', '】' });
                if (closeIdx < 0 && raw.Length < 24) {
                    display = "";
                } else {
                    PetGesture.ExtractTag(raw, out display);
                    if (display == "[需要截图]") display = "";
                }
            }
            streamBodyText.Text = display;

            if (stick) scroll.ScrollToEnd();
        }

        void StopStreamCard() {
            if (streamFlushTimer != null) streamFlushTimer.Stop();
            streamDirty = false;
            streamContentBuf.Length = 0;
            streamReasonBuf.Length = 0;
            if (streamCard != null) {
                turns.Children.Remove(streamCard);
                streamCard = null;
            }
            streamReasonBox = null;
            streamReasonHeader = null;
            streamReasonText = null;
            streamBodyText = null;
        }

        async Task<StreamResult> AskWithPicture(string question) {
            var endpoint = chat.Settings.Vision;
            if (String.IsNullOrEmpty(endpoint.ProtectedKey)) {
                throw new InvalidOperationException("这个问题需要看图。可在 API 设置中添加视觉模型，再点「看图提问」。");
            }
            SetThinkingStage("正在准备所选窗口的截图…");
            sourceText.Text = "一起看 · " + WindowReader.CurrentTitle(target);
            var picture = await Task.Run(() => WindowReader.Capture(target));
            pending.Token.ThrowIfCancellationRequested();
            if (Host == null || !Host.IsVisible) {
                throw new InvalidOperationException("请打开本对话并点「看图提问」确认截图。");
            }
            if (!Ui.ConfirmImage(Host, endpoint, picture)) {
                SetStatus("已取消本次截图。", false);
                return null;
            }
            SetThinkingStage("已发送截图，等待小丝侑回复…");
            return await chat.AskStream(endpoint, question, null, picture, true, prior, conversation.Deep, pending.Token, Notice, OnStreamReasoningDelta, OnStreamContentDelta);
        }

        void Notice(string message) {
            fallback = message;
            SetStatus(message, false);
        }

        async Task Send(bool picture, string repeat = null) {
            bool useAttachment = repeat == null || requiredAttachment != null;
            byte[] pendingImg = useAttachment ? attachedImage : null;
            string pendingImgName = useAttachment ? attachedImageName : null;
            string pendingFile = useAttachment ? attachedFileText : null;
            string pendingFileName = useAttachment ? attachedFileName : null;

            string question = repeat ?? input.Text.Trim();
            if (busy || (question.Length == 0 && pendingImg == null && pendingFile == null)) return;
            if (question.Length == 0) {
                question = pendingImg != null ? "请看看这张图片。" : ("请阅读附件：" + pendingFileName);
            }

            if (repeat == null) {
                foreach (var pair in Shortcuts) {
                    if (question != pair.Key && !question.StartsWith(pair.Key+" ") && !question.StartsWith(pair.Key+"\n")) continue;
                    if (pair.Key == "/总结当前窗口" && (target == null || pendingImg != null)) {
                        SetStatus("请先选择或继续一起看，并移除单独附加的图片。",true);
                        return;
                    }
                    string detail = question.Substring(pair.Key.Length).Trim();
                    if (target == null && detail.Length == 0 && pendingFile == null && pendingImg == null && !picture) {
                        SetStatus("请在短语后补充内容、添加附件，或选择一起看的窗口。",true);
                        return;
                    }
                    question = pair.Value + (detail.Length == 0 ? "" : "\n" + detail);
                    break;
                }
            }
            var command = (picture || pendingImg != null || pendingFile != null) ? Match.Empty : Regex.Match(question,
                @"^(?:小丝侑[，,、 ]*)?(?:请你|请|你能不能|你能|你可以|给我|你|快点|快|来)?\s*(?<direction>[向往]?[左右])?(?<verb>跑|跳)(?:一跑|一跳|跑|跳|起来|一下|一段|几步|两步|一步|步)?(?:给我看(?:看)?)?[吧呀啊好吗嘛吗！!？?。~～\s]*$");

            try {
                files.Refresh();
                if (removed) return;
                prior = conversation.Lines.ToList();
                if (repeat == null) files.Append(conversation, "user", question);
                else {
                    int index = conversation.Lines.FindLastIndex(l => l.role == "user");
                    prior = conversation.Lines.Take(index).ToList();
                }
            } catch (System.IO.IOException error) {
                SetStatus(error.Message, true);
                return;
            }

            var gesture = (picture || pendingImg != null || pendingFile != null) ? null : PetGesture.Command(question);
            bool localAction = command.Success || gesture != null;
            PetGesture aiEmotion = null;

            retryPicture = picture;
            requiredAttachment = pendingImgName ?? pendingFileName;
            requestRevision = conversation.Revision;
            pending = new CancellationTokenSource();
            fallback = null;
            stoppedByUser = false;
            thinkWatch = null;
            retryBtn.Visibility = Visibility.Collapsed;
            SetStatus("", false);
            if (repeat == null) {
                input.Clear();
            }
            if (useAttachment) ClearAttachment();

            busy = true;
            UpdateSendButton();
            Sync();

            if (!localAction) {
                animate("running");
                StartThinking(picture ? "正在准备所选窗口的截图…" : "正在等小丝侑回复…");
            }

            bool partialStopped = false;
            string capturedReasoning = null;
            double capturedSeconds = 0;
            try {
                string reply = null;
                StreamResult res = null;
                string memory = (picture || pendingImg != null || pendingFile != null) ? null : LocalChat.MemoryCommand(question);

                if (gesture != null) {
                    animate(gesture.Name);
                    reply = gesture.Reply;
                } else if (command.Success) {
                    bool jump = command.Groups["verb"].Value == "跳";
                    string direction = command.Groups["direction"].Value;
                    animate(jump ? "jumping" : direction.EndsWith("左") ? "running-left" : direction.EndsWith("右") ? "running-right" : "run");
                    reply = jump ? "跳一下！" : "我开跑啦！";
                } else if (memory != null) {
                    if (memory.Length == 0) throw new InvalidOperationException("请在「记住：」后写下要保存的内容。");
                    chat.Remember(memory);
                    reply = "记住了。你可以在「设置与记录 → 查看或删除长期记忆」里找到它。";
                } else if (pendingImg != null) {
                    var endpoint = chat.Settings.Vision;
                    if (String.IsNullOrEmpty(endpoint.ProtectedKey)) {
                        AttachImage(pendingImg, pendingImgName);
                        throw new InvalidOperationException("发送图片需要视觉模型。可在「API 设置 → 视觉模型」里配置。");
                    }
                    if (!Ui.ConfirmImage(Host, endpoint, pendingImg)) {
                        AttachImage(pendingImg, pendingImgName);
                        SetStatus("已取消发送图片。", false);
                        reply = null;
                    } else {
                        SetThinkingStage("已发送图片，等待小丝侑回复…");
                        res = await chat.AskStream(endpoint, question, null, pendingImg, true, prior, conversation.Deep, pending.Token, Notice, OnStreamReasoningDelta, OnStreamContentDelta);
                    }
                } else if (picture) {
                    if (target == null) throw new InvalidOperationException("请先选择要一起看的窗口。");
                    res = await AskWithPicture(question);
                } else {
                    if (String.IsNullOrEmpty(chat.Settings.Text.ProtectedKey)) {
                        throw new InvalidOperationException("请先在右上角「设置与记录 → API 设置」里填写文字 API 密钥。");
                    }
                    string excerpt = null;
                    if (target != null) {
                        sourceText.Text = "一起看 · " + WindowReader.CurrentTitle(target);
                        SetThinkingStage("正在读取所选窗口…");
                        bool ocr = forceOcr.IsChecked == true;
                        excerpt = await Task.Run(() => WindowReader.Read(target, ocr));
                    }
                    if (!String.IsNullOrEmpty(pendingFile)) {
                        string fileBlock = "【附件：" + pendingFileName + "】\n" + pendingFile;
                        excerpt = String.IsNullOrEmpty(excerpt) ? fileBlock : (excerpt + "\n\n" + fileBlock);
                    }
                    SetThinkingStage("正在等小丝侑回复…");
                    pending.Token.ThrowIfCancellationRequested();
                    res = await chat.AskStream(chat.Settings.Text, question, excerpt, null, target != null, prior, conversation.Deep, pending.Token, Notice, OnStreamReasoningDelta, OnStreamContentDelta);
                    if (target != null && res != null && res.Content == "[需要截图]" && !res.Stopped) {
                        StopStreamCard();
                        StartThinking("正在准备所选窗口的截图…");
                        res = await AskWithPicture(question);
                    }
                }

                if (res != null) {
                    partialStopped = res.Stopped;
                    capturedReasoning = res.Reasoning;
                    capturedSeconds = thinkWatch != null ? thinkWatch.Elapsed.TotalSeconds : 0;
                    string cleanReply;
                    aiEmotion = PetGesture.ExtractTag(res.Content, out cleanReply);
                    reply = String.IsNullOrEmpty(cleanReply) && aiEmotion != null ? aiEmotion.Reply : cleanReply;
                }
                if (reply == null) {
                    animate("idle");
                    return;
                }
                files.Refresh();
                // 只有手动停止可以保存半条回复。外部编辑使旧请求失效。
                if (removed || conversation.Revision != requestRevision) return;
                if (!partialStopped || !stoppedByUser) pending.Token.ThrowIfCancellationRequested();
                StopStreamCard();
                files.Append(conversation, "assistant", reply, capturedReasoning, capturedSeconds);
                if (partialStopped) {
                    SetStatus("已停止生成（已保留已输出内容）。", false);
                    retryBtn.Visibility = Visibility.Visible;
                } else {
                    SetStatus(fallback ?? "", false);
                    if (!localAction && onReplyReady != null) onReplyReady(conversation, reply);
                }
            } catch (OperationCanceledException) {
                if (stoppedByUser) {
                    SetStatus("已停止本次回复。", false);
                    retryBtn.Visibility = Visibility.Visible;
                } else if (!removed && !pending.IsCancellationRequested) {
                    SetStatus("API 请求超时，请重试。", true);
                    retryBtn.Visibility = Visibility.Visible;
                }
            } catch (Exception error) {
                SetStatus(error.GetBaseException().Message, true);
                retryBtn.Visibility = Visibility.Visible;
            } finally {
                if (!removed && conversation.Revision == requestRevision && retryBtn.Visibility == Visibility.Visible
                    && pendingFile != null && attachedFileText == null && attachedImage == null)
                    AttachTextFile(pendingFile, pendingFileName);
                StopThinking();
                StopStreamCard();
                if (pending != null) {
                    pending.Dispose();
                    pending = null;
                }
                busy = false;
                UpdateSendButton();
                if (!removed) {
                    Sync();
                    if (ShouldStickToBottom()) scroll.ScrollToEnd();
                }
                if (!localAction) animate("finished");
                if (aiEmotion != null && conversation.Revision == requestRevision && !removed && (DateTime.UtcNow - lastAutoEmotion).TotalSeconds >= 8) {
                    lastAutoEmotion = DateTime.UtcNow;
                    animate(aiEmotion.Name);
                }
            }
        }
    }
}
