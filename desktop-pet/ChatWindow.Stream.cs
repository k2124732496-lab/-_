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
        // 仅识别回复最开头单个允许的原地表情或自定义动作标记，避免正文示例、移动动作或工具名误触发。
        static readonly Regex LeadingEmotionTagRegex = new Regex(@"^\s*[\[【]\s*(?:动作|表情)\s*[:：]\s*([^\]】\r\n]+?)\s*[\]】]");
        string lastPetStateSnapshot;
        bool lastSendUsedPetState;
        SkinPack activeRequestPack;
        bool activeRequestBuiltIn;

        internal static PetGesture ExtractLeadingEmotionTag(string reply, out string cleanReply) {
            cleanReply = reply;
            if (String.IsNullOrEmpty(reply)) return null;
            Match m = LeadingEmotionTagRegex.Match(reply);
            if (!m.Success) return null;
            PetGesture matched = PetGesture.Find(m.Groups[1].Value);
            if (matched == null || !matched.IsExpression) return null;
            string rest = reply.Substring(m.Length);
            // 开头紧跟第二个标记视为示例或异常格式，不剥离也不触发。
            if (LeadingEmotionTagRegex.IsMatch(rest)) return null;
            cleanReply = Regex.Replace(rest, @"^\s*\r?\n+", "").TrimStart();
            return matched;
        }

        // 识别回复最开头单个自定义动作或当前角色实存的标准表情；缺失表情仅隐藏误输出标签，不假装表演。
        internal static bool TryExtractLeadingActionTag(
            string reply,
            SkinPack pack,
            bool builtIn,
            out string actionKey,
            out string fallbackReply,
            out string cleanReply) {
            actionKey = null;
            fallbackReply = null;
            cleanReply = reply;
            if (String.IsNullOrEmpty(reply)) return false;
            Match m = LeadingEmotionTagRegex.Match(reply);
            if (!m.Success) return false;
            string rest = reply.Substring(m.Length);
            if (LeadingEmotionTagRegex.IsMatch(rest)) return false;

            string tagName = m.Groups[1].Value.Trim();
            CharacterAction custom = pack != null ? CharacterActions.Match(pack, tagName) : null;
            if (custom != null) {
                actionKey = custom.Key;
                fallbackReply = !String.IsNullOrWhiteSpace(custom.reply) ? custom.reply.Trim() : custom.name;
                cleanReply = Regex.Replace(rest, @"^\s*\r?\n+", "").TrimStart();
                return true;
            }

            PetGesture matched = PetGesture.Find(tagName);
            if (matched != null && matched.IsExpression) {
                cleanReply = Regex.Replace(rest, @"^\s*\r?\n+", "").TrimStart();
                if (SupportsGesture(pack, builtIn, matched)) {
                    actionKey = matched.Name;
                    fallbackReply = matched.Reply;
                    return true;
                }
                return false;
            }
            return false;
        }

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

            var badge = Theme.AvatarBadge(30, CharacterHeadAvatar());
            badge.VerticalAlignment = VerticalAlignment.Top;
            badge.Margin = new Thickness(0, 2, 10, 0);
            var img = badge.Child as Image;
            if (img != null) headAvatars.Add(img);
            Grid.SetColumn(badge, 0);
            row.Children.Add(badge);

            var cardStack = new StackPanel { MaxWidth = 580 };

            streamReasonBox = new Border {
                Background = Theme.Paper,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 0, 0, 9),
                Visibility = Visibility.Collapsed
            };
            var reasonStack = new StackPanel();
            streamReasonExpanded = false;
            streamReasonRotate = new RotateTransform(0);
            var reasonChev = Theme.Icon("chevron-right", 11, Theme.Muted);
            reasonChev.Margin = new Thickness(0, 0, 6, 0);
            reasonChev.RenderTransformOrigin = new Point(0.5, 0.5);
            reasonChev.RenderTransform = streamReasonRotate;
            streamReasonHeader = new StackPanel {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent
            };
            streamReasonHeader.Children.Add(reasonChev);
            streamReasonHeader.Children.Add(new TextBlock {
                Text = "思考过程",
                FontSize = 11.5,
                FontWeight = FontWeights.Medium,
                Foreground = Theme.Muted,
                VerticalAlignment = VerticalAlignment.Center
            });
            streamReasonText = new TextBlock {
                FontSize = 12.5 * Theme.ReadScale,
                Foreground = Theme.Muted,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 19 * Theme.ReadScale,
                Margin = new Thickness(0, 6, 0, 0)
            };
            var reasonScroll = new ScrollViewer {
                Content = streamReasonText,
                MaxHeight = 160,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Visibility = Visibility.Collapsed
            };
            streamReasonHeader.MouseLeftButtonDown += delegate {
                streamReasonExpanded = !streamReasonExpanded;
                streamReasonRotate.BeginAnimation(RotateTransform.AngleProperty,
                    new DoubleAnimation(streamReasonExpanded ? 90 : 0, new Duration(TimeSpan.FromMilliseconds(180))) {
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                    });
                reasonScroll.Visibility = streamReasonExpanded ? Visibility.Visible : Visibility.Collapsed;
            };
            reasonStack.Children.Add(streamReasonHeader);
            reasonStack.Children.Add(reasonScroll);
            streamReasonBox.Child = reasonStack;
            cardStack.Children.Add(streamReasonBox);

            streamBodyHost = new ContentControl { Focusable = false };
            cardStack.Children.Add(streamBodyHost);

            var card = new Border {
                Background = Theme.Surface,
                BorderBrush = Theme.Border,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4, 15, 15, 15),
                Padding = new Thickness(15, 11, 15, 11),
                Child = cardStack
            };
            Grid.SetColumn(card, 1);
            row.Children.Add(card);

            streamCard = new Border { Child = row };
            AmbientEffects.AnimateExpoIn(streamCard, 10, 0.28, 0);
            turns.Children.Add(streamCard);
            if (ShouldStickToBottom()) scroll.ScrollToEnd();

            if (streamFlushTimer == null) {
                streamFlushTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(110) };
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
            string trimmedStart = raw.TrimStart();
            if (trimmedStart.Length > 0 && (trimmedStart[0] == '[' || trimmedStart[0] == '【')) {
                int closeIdx = trimmedStart.IndexOfAny(new char[] { ']', '】' });
                if (closeIdx < 0 && trimmedStart.IndexOf('\n') < 0 && trimmedStart.Length < 48) {
                    display = "";
                } else if (closeIdx >= 0) {
                    string unusedKey, unusedFallback;
                    TryExtractLeadingActionTag(raw, activeRequestPack, activeRequestBuiltIn, out unusedKey, out unusedFallback, out display);
                    if (display.Trim() == "[需要截图]") display = "";
                }
            }
            if (streamBodyHost != null) {
                streamBodyHost.Content = MarkdownView.RenderStreaming(display, files.Folder);
            }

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
            streamReasonRotate = null;
            streamReasonText = null;
            streamBodyHost = null;
        }

        async Task<StreamResult> AskWithPicture(string promptToSend, string displayQuestion, ChatPersonaSnapshot snapshot = null) {
            var endpoint = chat.Settings.Vision;
            if (String.IsNullOrEmpty(endpoint.ProtectedKey)) {
                throw new InvalidOperationException("这个问题需要看图。可在 API 设置中添加视觉模型，再点「看图」。");
            }
            SetThinkingStage("正在准备所选窗口的截图…");
            string winTitle = WindowReader.CurrentTitle(target);
            sourceText.Text = "一起看 · " + winTitle;
            var picture = await Task.Run(() => WindowReader.Capture(target));
            pending.Token.ThrowIfCancellationRequested();
            if (Host == null || !Host.IsVisible) {
                throw new InvalidOperationException("请打开本对话并点「看图」确认截图。");
            }
            if (!Ui.ConfirmImage(Host, endpoint, picture)) {
                SetStatus("已取消本次截图。", false);
                return null;
            }
            SaveThumbnailIntoLastUserLine(picture, "陪读窗口 · " + winTitle);
            string waitingName = (snapshot != null && !String.IsNullOrWhiteSpace(snapshot.CharacterName)) ? snapshot.CharacterName : CharacterName();
            SetThinkingStage("已发送截图，等待" + waitingName + "回复…");
            return await chat.AskStream(endpoint, promptToSend, null, picture, true, prior, conversation.Deep, pending.Token, Notice, OnStreamReasoningDelta, OnStreamContentDelta, null, null, snapshot);
        }

        void SaveThumbnailIntoLastUserLine(byte[] png, string sourceLabel) {
            try {
                string rel = files.SaveAttachmentThumbnail(png);
                if (rel == null) return;
                int lastUser = conversation.Lines.FindLastIndex(l => l.role == "user");
                if (lastUser < 0) return;
                string existing = conversation.Lines[lastUser].content ?? "";
                if (existing.IndexOf("](附件/", StringComparison.Ordinal) >= 0) return;
                var nextLines = new List<Line>(conversation.Lines);
                nextLines[lastUser] = new Line {
                    role = "user",
                    content = existing + "\n\n![来源：" + sourceLabel.Replace("]", "）") + "](" + rel + ")"
                };
                files.ReplaceLines(conversation, nextLines);
                requestRevision = conversation.Revision;
            } catch (Exception) { }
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

            // 发送前按对话所属角色锁定人设与外观快照；缺主包时直接拦截，禁止代答也不写入脏历史。
            string requestCharId = CharacterId;
            bool requestBuiltIn = IsBuiltInCharacter;
            if (!IsCharacterAvailable()) {
                SetStatus(MissingMainPackHint, true);
                return;
            }
            SkinPack requestPack = ResolveAppearancePack();
            string[] requestActionTags = CollectAvailableActionTags(requestPack, requestBuiltIn);
            ChatPersonaSnapshot requestSnapshot;
            try {
                requestSnapshot = chat.CaptureCharacterSnapshot(requestCharId, requestActionTags);
            } catch (Exception error) {
                SetStatus(error.GetBaseException().Message, true);
                return;
            }
            string requestCharName = requestSnapshot.CharacterName;

            string promptToSend = question;
            string expandedPrompt, shortcutError;
            if (ExpandShortcut(question, target != null, pendingImg != null, pendingFile != null, picture, out expandedPrompt, out shortcutError)) {
                if (shortcutError != null) {
                    SetStatus(shortcutError, true);
                    return;
                }
                promptToSend = expandedPrompt;
            }

            // 发送用户自带图片前先确认，取消时不会往聊天记录里写入空提问。
            if (pendingImg != null) {
                var visionEp = chat.Settings.Vision;
                if (String.IsNullOrEmpty(visionEp.ProtectedKey)) {
                    SetStatus("发送图片需要视觉模型。可在「API 设置 → 视觉模型」里配置。", true);
                    return;
                }
                if (!Ui.ConfirmImage(Host, visionEp, pendingImg)) {
                    SetStatus("已取消发送图片。", false);
                    return;
                }
            }

            string savedQuestion = question;
            if (pendingImg != null && repeat == null) {
                try {
                    string rel = files.SaveAttachmentThumbnail(pendingImg);
                    if (rel != null) {
                        string src = (pendingImgName ?? "图片附件").Replace("]", "）");
                        savedQuestion = question + "\n\n![来源：" + src + "](" + rel + ")";
                    }
                } catch (Exception) { }
            }

            bool isRetry = false;
            try {
                files.Refresh();
                if (removed) return;
                prior = conversation.Lines.ToList();
                int lastUserIdx = repeat == null ? -1 : conversation.Lines.FindLastIndex(l => l.role == "user");
                isRetry = repeat != null && lastUserIdx >= 0;
                if (!isRetry) files.Append(conversation, "user", savedQuestion);
                else prior = conversation.Lines.Take(lastUserIdx).ToList();
            } catch (System.IO.IOException error) {
                SetStatus(error.Message, true);
                return;
            }

            string localActionKey = null;
            string localActionReply = null;
            bool localAction = !(picture || pendingImg != null || pendingFile != null)
                && TryMatchLocalAction(question, requestPack, requestBuiltIn, requestCharName, out localActionKey, out localActionReply);
            string aiActionKey = null;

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

            activeRequestPack = requestPack;
            activeRequestBuiltIn = requestBuiltIn;
            busy = true;
            UpdateSendButton();
            Sync();

            if (!localAction) {
                animate("running");
                StartThinking(picture ? "正在准备所选窗口的截图…" : "正在等" + requestCharName + "回复…");
            }

            bool partialStopped = false;
            string capturedReasoning = null;
            double capturedSeconds = 0;
            WindowReadResult capturedExcerpt = null;
            try {
                string reply = null;
                StreamResult res = null;
                string memory = (picture || pendingImg != null || pendingFile != null) ? null : LocalChat.MemoryCommand(question);

                if (!isRetry) {
                    // 非纯文字分支默认清空上次状态快照，防止串用到后续重试。
                    lastPetStateSnapshot = null;
                    lastSendUsedPetState = false;
                }

                if (localAction) {
                    animate(localActionKey);
                    reply = localActionReply;
                } else if (memory != null) {
                    if (memory.Length == 0) throw new InvalidOperationException("请在「记住：」后写下要保存的内容。");
                    chat.Remember(memory);
                    reply = "记住了。你可以在「设置与记录 → 查看或删除长期记忆」里找到它。";
                } else if (pendingImg != null) {
                    var endpoint = chat.Settings.Vision;
                    SetThinkingStage("已发送图片，等待" + requestCharName + "回复…");
                    res = await chat.AskStream(endpoint, promptToSend, null, pendingImg, true, prior, conversation.Deep, pending.Token, Notice, OnStreamReasoningDelta, OnStreamContentDelta, null, null, requestSnapshot);
                } else if (picture) {
                    if (target == null) throw new InvalidOperationException("请先选择要一起看的窗口。");
                    res = await AskWithPicture(promptToSend, savedQuestion, requestSnapshot);
                } else {
                    if (String.IsNullOrEmpty(chat.Settings.Text.ProtectedKey)) {
                        throw new InvalidOperationException("请先在右上角「设置与记录 → API 设置」里填写文字 API 密钥。");
                    }
                    string excerpt = null;
                    string excerptHeader = null;
                    if (target != null) {
                        sourceText.Text = "一起看 · " + WindowReader.CurrentTitle(target);
                        SetThinkingStage("正在读取所选窗口…");
                        bool ocr = forceOcr.IsChecked == true;
                        capturedExcerpt = await Task.Run(() => WindowReader.ReadDetailed(target, ocr));
                        lastWindowRead = capturedExcerpt;
                        excerpt = capturedExcerpt.Text;
                        excerptHeader = capturedExcerpt.UsedOcr
                            ? "【本次所选窗口的文字（来源：本地 OCR 识别，共 " + capturedExcerpt.LineCount + " 行；OCR 对换行与空白排版可能存在误差，若问题涉及换行或排版请提醒用户核对原窗口）】"
                            : "【本次所选窗口的文字（来源：UI 正文直读，共 " + capturedExcerpt.LineCount + " 行；文本中的换行符代表原窗口的真实换行，请严格按换行判断行数，若涉及视觉排版细节不确定请提示用户核对原窗口）】";
                    }
                    if (!String.IsNullOrEmpty(pendingFile)) {
                        string fileBlock = "【附件：" + pendingFileName + "】\n" + pendingFile;
                        excerpt = String.IsNullOrEmpty(excerpt) ? fileBlock : (excerpt + "\n\n" + fileBlock);
                    }
                    // 仅对用户主动的普通纯文字发送附带该角色定向状态；关闭联动或非纯文字请求不携带，重试沿用快照。
                    string petState = null;
                    bool plainTextChat = target == null && String.IsNullOrEmpty(pendingFile);
                    if (plainTextChat && chat.Life != null && chat.Life.LinkEnabled) {
                        if (!isRetry) {
                            petState = chat.Life.ChatStateFor(requestCharId, ResolveStateOutfit(requestCharId, requestPack));
                            if (String.IsNullOrWhiteSpace(petState)) petState = null;
                            lastPetStateSnapshot = petState;
                            lastSendUsedPetState = petState != null;
                        } else if (lastSendUsedPetState) {
                            petState = lastPetStateSnapshot;
                        }
                    }
                    SetThinkingStage("正在等" + requestCharName + "回复…");
                    pending.Token.ThrowIfCancellationRequested();
                    res = await chat.AskStream(chat.Settings.Text, promptToSend, excerpt, null, target != null, prior, conversation.Deep, pending.Token, Notice, OnStreamReasoningDelta, OnStreamContentDelta, excerptHeader, petState, requestSnapshot);
                    if (target != null && res != null && res.Content == "[需要截图]" && !res.Stopped) {
                        StopStreamCard();
                        StartThinking("正在准备所选窗口的截图…");
                        res = await AskWithPicture(promptToSend, savedQuestion, requestSnapshot);
                    }
                }

                if (res != null) {
                    partialStopped = res.Stopped;
                    capturedReasoning = res.Reasoning;
                    capturedSeconds = thinkWatch != null ? thinkWatch.Elapsed.TotalSeconds : 0;
                    string extractedKey, extractedFallback, cleanReply;
                    bool matchedAction = TryExtractLeadingActionTag(res.Content, requestPack, requestBuiltIn, out extractedKey, out extractedFallback, out cleanReply);
                    // 仅完整回复开头单个允许的动作或表情标记才触发，半条回复不触发也不奖励。
                    if (!partialStopped && matchedAction && !String.IsNullOrEmpty(extractedKey)) {
                        aiActionKey = extractedKey;
                    }
                    reply = String.IsNullOrEmpty(cleanReply) && !String.IsNullOrEmpty(aiActionKey) ? extractedFallback : cleanReply;
                }
                if (String.IsNullOrEmpty(reply)) {
                    animate("idle");
                    return;
                }
                files.Refresh();
                // 只有手动停止可以保存半条回复。外部编辑使旧请求失效。
                if (removed || conversation.Revision != requestRevision) return;
                if (!partialStopped || !stoppedByUser) pending.Token.ThrowIfCancellationRequested();
                StopStreamCard();
                files.Append(conversation, "assistant", reply, capturedReasoning, capturedSeconds, capturedExcerpt);
                if (partialStopped) {
                    SetStatus("已停止生成（已保留已输出内容）。", false);
                    retryBtn.Visibility = Visibility.Visible;
                } else {
                    string bondNotice = (!localAction && chat.Life != null) ? chat.Life.InteractFor(requestCharId, "聊天") : null;
                    string statusMsg = fallback ?? "";
                    if (!String.IsNullOrEmpty(bondNotice)) {
                        statusMsg = String.IsNullOrEmpty(statusMsg) ? bondNotice : (statusMsg + " · " + bondNotice);
                    }
                    SetStatus(statusMsg, false);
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
                activeRequestPack = null;
                activeRequestBuiltIn = false;
                busy = false;
                UpdateSendButton();
                if (!removed) {
                    Sync();
                    if (ShouldStickToBottom()) scroll.ScrollToEnd();
                }
                if (!localAction) animate("finished");
                if (!partialStopped && !String.IsNullOrEmpty(aiActionKey) && conversation.Revision == requestRevision && !removed
                    && String.Equals(CharacterId, CharacterCatalog.ActiveId, StringComparison.Ordinal)
                    && (DateTime.UtcNow - lastAutoEmotion).TotalSeconds >= 8) {
                    lastAutoEmotion = DateTime.UtcNow;
                    animate(aiActionKey);
                }
            }
        }
    }
}
