using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Data;
using System.Windows.Input;
using TensorStack.Common;
using TensorStack.WPF.Resources;
using TensorStack.WPF.Services;

namespace TensorStack.WPF.Controls
{
    public partial class MarkdownElement : BaseControl
    {
        private static readonly SemaphoreSlim _environmentLock = new(1, 1);
        private static CoreWebView2Environment _environment;
        private readonly SemaphoreSlim _updateLock = new(1, 1);
        private readonly SemaphoreSlim _switchLock = new(1, 1);
        private readonly SemaphoreSlim _contentLock = new(1, 1);
        private readonly StringBuilder _text = new();
        private WebView2 WebViewer;
        private TaskCompletionSource<bool> _pageReady;
        private bool _isInitialized;
        private bool _isWebViewFailed;
        private bool _isNavigationAllowed;
        private bool _isUpdatePending;
        private bool _isContentReady;
        private int _cacheLength;
        private int _checkpointLength;
        private int _textVersion;

        // The browser context menu items that are kept, everything else is removed
        private static readonly string[] _allowedContextMenuItems =
        [
            "copy",
            "selectAll",
            "copyLinkLocation",
            "copyImage"
        ];

        /// <summary>
        /// Initializes a new instance of the <see cref="MarkdownElement"/> class.
        /// </summary>
        public MarkdownElement()
        {
            SaveCommand = new AsyncRelayCommand<bool>(SaveAsync, (s) => IsInputEnabled);
            CopyCommand = new AsyncRelayCommand<bool>(CopyAsync, (s) => IsInputEnabled);
            CopyResponseCommand = new AsyncRelayCommand<bool>(CopyResponseAsync, (s) => IsInputEnabled);
            CopyThinkingCommand = new AsyncRelayCommand<bool>(CopyThinkingAsync, (s) => IsInputEnabled);
            InitializeComponent();
        }

        public static readonly DependencyProperty SettingsProperty = DependencyProperty.Register(nameof(Settings), typeof(IUIConfiguration), typeof(MarkdownElement));
        public static readonly DependencyProperty MarkdownProperty = DependencyProperty.Register(nameof(Markdown), typeof(string), typeof(MarkdownElement), new PropertyMetadata<MarkdownElement, string>((c, e) => c.SetTextAsync(e)));
        public static readonly DependencyProperty IsMarkdownEnabledProperty = DependencyProperty.Register(nameof(IsMarkdownEnabled), typeof(bool), typeof(MarkdownElement), new PropertyMetadata<MarkdownElement>((c) => c.SwitchViewAsync()));
        public static readonly DependencyProperty IsScrollToBottomEnabledProperty = DependencyProperty.Register(nameof(IsScrollToBottomEnabled), typeof(bool), typeof(MarkdownElement), new PropertyMetadata<MarkdownElement>((c) => c.UpdateAutoScroll()));
        public static readonly DependencyProperty IsThinkingVisibleProperty = DependencyProperty.Register(nameof(IsThinkingVisible), typeof(bool), typeof(MarkdownElement), new PropertyMetadata<MarkdownElement>((c) => c.UpdateThinking()) { DefaultValue = true });
        public static readonly DependencyProperty IsThinkingPanelVisibleProperty = DependencyProperty.Register(nameof(IsThinkingPanelVisible), typeof(bool), typeof(MarkdownElement), new PropertyMetadata<MarkdownElement>((c) => c.UpdateThinkingPanel()) { DefaultValue = true });
        public static readonly DependencyProperty IsMessageActionsEnabledProperty = DependencyProperty.Register(nameof(IsMessageActionsEnabled), typeof(bool), typeof(MarkdownElement), new PropertyMetadata<MarkdownElement>((c) => c.UpdateMessageActions()));
        public static readonly DependencyProperty IsInputEnabledProperty = DependencyProperty.Register(nameof(IsInputEnabled), typeof(bool), typeof(MarkdownElement), new PropertyMetadata(true));
        public static readonly DependencyProperty IsContextMenuEnabledProperty = DependencyProperty.Register(nameof(IsContextMenuEnabled), typeof(bool), typeof(MarkdownElement), new PropertyMetadata(true));
        public AsyncRelayCommand<bool> SaveCommand { get; }
        public AsyncRelayCommand<bool> CopyCommand { get; }
        public AsyncRelayCommand<bool> CopyResponseCommand { get; }
        public AsyncRelayCommand<bool> CopyThinkingCommand { get; }
        public bool IsConversationMode { get; set; }
        public event EventHandler<MarkdownMessageAction> MessageAction;
        /// <summary>
        /// Gets or sets the settings.
        /// </summary>
        public IUIConfiguration Settings
        {
            get { return (IUIConfiguration)GetValue(SettingsProperty); }
            set { SetValue(SettingsProperty, value); }
        }

        /// <summary>
        /// Gets or sets the markdown.
        /// </summary>
        public string Markdown
        {
            get { return (string)GetValue(MarkdownProperty); }
            set { SetValue(MarkdownProperty, value); }
        }

        /// <summary>
        /// Gets or sets a value indicating whether the markdown view is enabled.
        /// </summary>
        public bool IsMarkdownEnabled
        {
            get { return (bool)GetValue(IsMarkdownEnabledProperty); }
            set { SetValue(IsMarkdownEnabledProperty, value); }
        }

        /// <summary>
        /// Gets or sets a value indicating whether this instance is scroll to bottom enabled.
        /// </summary>
        public bool IsScrollToBottomEnabled
        {
            get { return (bool)GetValue(IsScrollToBottomEnabledProperty); }
            set { SetValue(IsScrollToBottomEnabledProperty, value); }
        }

        /// <summary>
        /// Gets or sets the thinking visibility.
        /// </summary>
        public bool IsThinkingVisible
        {
            get { return (bool)GetValue(IsThinkingVisibleProperty); }
            set { SetValue(IsThinkingVisibleProperty, value); }
        }

        /// <summary>
        /// Gets or sets a value indicating whether the thinking and tool call panels are shown at all.
        /// </summary>
        public bool IsThinkingPanelVisible
        {
            get { return (bool)GetValue(IsThinkingPanelVisibleProperty); }
            set { SetValue(IsThinkingPanelVisibleProperty, value); }
        }

        /// <summary>
        /// Gets or sets a value indicating whether the buttons on the messages of a conversation are shown.
        /// </summary>
        public bool IsMessageActionsEnabled
        {
            get { return (bool)GetValue(IsMessageActionsEnabledProperty); }
            set { SetValue(IsMessageActionsEnabledProperty, value); }
        }

        /// <summary>
        /// Gets or sets if input actions are enabled.
        /// </summary>
        public bool IsInputEnabled
        {
            get { return (bool)GetValue(IsInputEnabledProperty); }
            set { SetValue(IsInputEnabledProperty, value); }
        }

        /// <summary>
        /// Gets or sets if ContextMenus are enabled.
        /// </summary>
        public bool IsContextMenuEnabled
        {
            get { return (bool)GetValue(IsContextMenuEnabledProperty); }
            set { SetValue(IsContextMenuEnabledProperty, value); }
        }

        /// <summary>
        /// Gets the markup length.
        /// </summary>
        public int Length => _text.Length;

        /// <summary>
        /// Gets a value indicating whether this instance is content ready.
        /// </summary>
        public bool IsContentReady
        {
            get { return _isContentReady; }
            private set { SetProperty(ref _isContentReady, value); }
        }


        /// <summary>
        /// Set the body content.
        /// </summary>
        /// <param name="content">The content.</param>
        public async Task SetTextAsync(string content)
        {
            var textVersion = ++_textVersion;
            await _contentLock.WaitAsync();
            try
            {
                // Replaced by a newer call while waiting
                if (textVersion != _textVersion)
                    return;

                await ClearContentAsync();
                AppendContent(content);
                await UpdateWebView(true);
                await CommitHtmlBody();
                _cacheLength = Length;
                if (IsScrollToBottomEnabled)
                    await ScrollToEnd();
            }
            finally
            {
                _contentLock.Release();
            }
        }


        /// <summary>
        /// Appends text content to the end of the body.
        /// </summary>
        /// <param name="content">The content.</param>
        public Task AppendStreamAsync(string content)
        {
            AppendContent(content);
            _ = UpdateWebView();
            return Task.CompletedTask;
        }


        /// <summary>
        /// Add a complete message and cache the body content.
        /// </summary>
        /// <param name="content">The content.</param>
        public async Task AppendTextAsync(string content)
        {
            await _contentLock.WaitAsync();
            try
            {
                AppendContent(content);
                await UpdateWebView(true);
                await CommitHtmlBody();
                _cacheLength = Length;
            }
            finally
            {
                _contentLock.Release();
            }
        }


        /// <summary>
        /// Reload the body content
        /// </summary>
        public async Task ReloadAsync()
        {
            await _contentLock.WaitAsync();
            try
            {
                // Committed content
                var committedLength = Math.Min(_cacheLength, Length);
                _cacheLength = 0;
                await ClearHtmlBody();
                await UpdateWebView(true, committedLength);
                await CommitHtmlBody();
                _cacheLength = committedLength;

                // Stream content
                await UpdateWebView(true);
            }
            finally
            {
                _contentLock.Release();
            }
        }


        /// <summary>
        /// Clears body content.
        /// </summary>
        /// <returns>Task.</returns>
        public async Task ClearAsync()
        {
            await _contentLock.WaitAsync();
            try
            {
                await ClearContentAsync();
            }
            finally
            {
                _contentLock.Release();
            }
        }


        /// <summary>
        /// Clears body content and closes the WebView.
        /// </summary>
        /// <returns>Task.</returns>
        public async Task CloseAsync()
        {
            await _contentLock.WaitAsync();
            try
            {
                _cacheLength = 0;
                _checkpointLength = 0;
                ClearContent();

                // Wait for any update in progress before the WebView is destroyed
                await _updateLock.WaitAsync();
                try
                {
                    DestroyWebView();
                    UpdateViewVisibility();
                }
                finally
                {
                    _updateLock.Release();
                }
            }
            finally
            {
                _contentLock.Release();
            }
        }


        /// <summary>
        /// Gets the plain text.
        /// </summary>
        public string GetPlainText()
        {
            return _text.ToString();
        }


        /// <summary>
        /// Gets the thinking text.
        /// </summary>
        public string GetThinkingText()
        {
            return MarkdownConverter.GetThinkingText(_text.ToString(), IsConversationMode);
        }


        /// <summary>
        /// Gets the response text.
        /// </summary>
        public string GetResponseText()
        {
            return MarkdownConverter.GetResponseText(_text.ToString(), IsConversationMode);
        }


        /// <summary>
        /// Gets the HTML page.
        /// </summary>
        public string GetHtmlPage()
        {
            return MarkdownConverter.BuildCleanHtml(_text.ToString());
        }


        /// <summary>
        /// Save the content
        /// </summary>
        /// <param name="isFormatted">if set to <c>true</c> format the output.</param>
        public async Task SaveAsync(bool isFormatted)
        {
            if (!IsInputEnabled)
                return;

            try
            {
                if (isFormatted)
                {
                    var saveFilename = await DialogService.SaveFileAsync(Default.SaveHtml, "ModelOutput", filter: $"{string.Format(Default.FilesFormat, "HTML")} (*.html)|*.html", defualtExt: "html");
                    if (!string.IsNullOrEmpty(saveFilename))
                    {
                        await File.WriteAllTextAsync(saveFilename, MarkdownConverter.BuildCleanHtml(_text.ToString()));
                    }
                }
                else
                {
                    var saveFilename = await DialogService.SaveFileAsync(Default.SaveText, "ModelOutput", filter: $"{Default.TextFiles} (*.md;*.txt;*.json;)|*.md;*.txt;*.json;|{string.Format(Default.FilesFormat, "HTML")} (*.html)|*.html|{Default.AllFiles}|*.*", defualtExt: "md");
                    if (!string.IsNullOrEmpty(saveFilename))
                    {
                        var content = !Path.GetExtension(saveFilename).Equals(".html", StringComparison.OrdinalIgnoreCase)
                            ? _text.ToString()
                            : MarkdownConverter.BuildCleanHtml(_text.ToString());
                        await File.WriteAllTextAsync(saveFilename, content);
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[WebView] [Exception] SaveAsync: {ex.Message}");
                await DialogService.ShowErrorAsync(Default.SaveAs, ex.Message);
            }
        }


        /// <summary>
        /// Saves the code of a code block to a file the user picks, the extension of the language of the block is suggested.
        /// </summary>
        /// <param name="code">The code.</param>
        /// <param name="extension">The file extension of the language of the block.</param>
        private async Task SaveCodeAsync(string code, string extension)
        {
            if (string.IsNullOrWhiteSpace(code))
                return;

            try
            {
                if (string.IsNullOrEmpty(extension) || extension.Length > 10 || !extension.All(char.IsAsciiLetterOrDigit))
                    extension = "txt";

                var filter = $"{string.Format(Default.FilesFormat, extension.ToUpperInvariant())} (*.{extension})|*.{extension}|{Default.AllFiles}|*.*";
                var saveFilename = await DialogService.SaveFileAsync(Default.SaveAs, "ModelOutput", filter: filter, defualtExt: extension);
                if (!string.IsNullOrEmpty(saveFilename))
                {
                    await File.WriteAllTextAsync(saveFilename, code.Trim('\r', '\n') + "\n");
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[WebView] [Exception] SaveCodeAsync: {ex.Message}");
                await DialogService.ShowErrorAsync(Default.SaveAs, ex.Message);
            }
        }


        /// <summary>
        /// Copy the content to clipboard
        /// </summary>
        /// <param name="isFormatted">if set to <c>true</c> format the output.</param>
        public async Task CopyAsync(bool isFormatted)
        {
            if (!IsInputEnabled)
                return;

            var content = isFormatted ? GetHtmlPage() : _text.ToString();
            await ClipboardManager.SetTextAsync(content);
        }


        /// <summary>
        /// Copy the response to clipboard
        /// </summary>
        /// <param name="isFormatted">if set to <c>true</c> format the output.</param>
        public async Task CopyResponseAsync(bool isFormatted)
        {
            if (!IsInputEnabled)
                return;

            var content = GetResponseText();
            if (isFormatted)
            {
                content = MarkdownConverter.BuildCleanHtml(content);
            }
            await ClipboardManager.SetTextAsync(content);
        }


        /// <summary>
        /// Copy the thinking to clipboard
        /// </summary>
        /// <param name="isFormatted">if set to <c>true</c> format the output.</param>
        public async Task CopyThinkingAsync(bool isFormatted)
        {
            if (!IsInputEnabled)
                return;

            var content = GetThinkingText();
            if (isFormatted)
            {
                content = MarkdownConverter.BuildCleanHtml(content);
            }
            await ClipboardManager.SetTextAsync(content);
        }


        /// <summary>
        /// Invoked when an unhandled <see cref="E:System.Windows.Input.Mouse.MouseEnter" /> attached event is raised on this element. Implement this method to add class handling for this event.
        /// </summary>
        /// <param name="e">The <see cref="T:System.Windows.Input.MouseEventArgs" /> that contains the event data.</param>
        protected override void OnMouseEnter(MouseEventArgs e)
        {
            base.OnMouseEnter(e);
            if (!IsKeyboardFocusWithin)
                Focus();
        }


        /// <summary>
        /// Switch view (Markdown/PlainText)
        /// </summary>
        private async Task SwitchViewAsync()
        {
            await _switchLock.WaitAsync();
            try
            {
                if (IsMarkdownEnabled)
                {
                    _isWebViewFailed = false;
                    await ReloadAsync();
                }
                UpdateViewVisibility();
            }
            finally
            {
                _switchLock.Release();
            }
        }


        /// <summary>
        /// Shows the WebView, or the plain text view if markdown is disabled or the WebView failed.
        /// </summary>
        private void UpdateViewVisibility()
        {
            var isWebView = IsMarkdownEnabled && !_isWebViewFailed;
            WebViewerContainer.Visibility = isWebView ? Visibility.Visible : Visibility.Collapsed;
            ScrollViewerHost.Visibility = isWebView ? Visibility.Collapsed : Visibility.Visible;
        }


        /// <summary>
        /// Clears the text and the HTML body.
        /// </summary>
        private async Task ClearContentAsync()
        {
            _cacheLength = 0;
            _checkpointLength = 0;
            ClearContent();
            await ClearHtmlBody();
        }


        /// <summary>
        /// Appends content to the text.
        /// </summary>
        /// <param name="content">The content.</param>
        private void AppendContent(string content)
        {
            _text.Append(content);
            TextViewer.AppendText(content);
            NotifyContentChanged();
        }


        /// <summary>
        /// Clears the text.
        /// </summary>
        private void ClearContent()
        {
            _text.Clear();
            TextViewer.Clear();
            NotifyContentChanged();
        }


        /// <summary>
        /// Notifies that the length of the text changed.
        /// </summary>
        private void NotifyContentChanged()
        {
            NotifyPropertyChanged(nameof(Length));
            IsContentReady = Length > 0;
        }


        /// <summary>
        /// Updates the WebView.
        /// </summary>
        /// <param name="wait">if set to <c>true</c> wait for an update in progress, otherwise leave it to that update.</param>
        /// <param name="length">The length of the text to render, the full text if negative.</param>
        private async Task UpdateWebView(bool wait = false, int length = -1)
        {
            if (!IsMarkdownEnabled || _isWebViewFailed)
                return;

            _isUpdatePending = true;
            if (!await _updateLock.WaitAsync(wait ? -1 : 0))
                return;

            try
            {
                if (!_isInitialized)
                {
                    if (Length == 0)
                        return;

                    await CreateWebViewAsync();
                }

                if (wait)
                    _isUpdatePending = true;

                while (_isUpdatePending)
                {
                    _isUpdatePending = false;
                    await UpdateHtmlBody(length, wait);
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[WebView] [Exception] UpdateWebView: {ex.Message}");
            }
            finally
            {
                _updateLock.Release();
            }
        }


        /// <summary>
        /// Updates the HTML body.
        /// </summary>
        /// <param name="length">The length of the text to render, the full text if negative.</param>
        /// <param name="isReset">if set to <c>true</c> everything after the committed content is rendered again, otherwise only the content after the last checkpoint.</param>
        private async Task UpdateHtmlBody(int length = -1, bool isReset = false)
        {
            if (!_isInitialized)
                return;

            try
            {
                var end = length < 0 ? _text.Length : Math.Min(length, _text.Length);
                if (end <= _cacheLength)
                    return;

                if (isReset)
                {
                    _checkpointLength = _cacheLength;
                    var resetHtml = MarkdownConverter.BuildBody(_text.ToString(_cacheLength, end - _cacheLength), IsThinkingVisible);
                    await WebViewer.CoreWebView2.ExecuteScriptAsync($"updateStreamContent({JsonSerializer.Serialize(resetHtml)}, true);");
                    return;
                }

                var start = Math.Max(_cacheLength, _checkpointLength);
                if (end <= start)
                    return;

                var streamBody = MarkdownConverter.BuildStreamBody(_text.ToString(start, end - start), IsThinkingVisible);
                if (streamBody.Checkpoint == 0)
                {
                    await WebViewer.CoreWebView2.ExecuteScriptAsync($"updateStreamContent({JsonSerializer.Serialize(streamBody.StreamHtml)}, false);");
                    return;
                }

                await WebViewer.CoreWebView2.ExecuteScriptAsync($"checkpointStreamContent({JsonSerializer.Serialize(streamBody.CheckpointHtml)});updateStreamContent({JsonSerializer.Serialize(streamBody.StreamHtml)}, false);");
                _checkpointLength = start + streamBody.Checkpoint;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[WebView] [Exception] UpdateHtmlBody: {ex.Message}");
            }
        }


        /// <summary>
        /// Clears the HTML body.
        /// </summary>
        private async Task ClearHtmlBody()
        {
            if (!_isInitialized)
                return;

            try
            {
                await WebViewer.CoreWebView2.ExecuteScriptAsync("clearBody();");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[WebView] [Exception] ClearHtmlBody: {ex.Message}");
            }
        }


        /// <summary>
        /// Commits the HTML body.
        /// </summary>
        private async Task CommitHtmlBody()
        {
            if (!_isInitialized)
                return;

            try
            {
                await WebViewer.CoreWebView2.ExecuteScriptAsync("commitStreamContent();");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[WebView] [Exception] CommitHtmlBody: {ex.Message}");
            }
        }


        /// <summary>
        /// Updates the thinking section visibility.
        /// </summary>
        private async Task UpdateThinking()
        {
            if (!_isInitialized || Length == 0)
                return;

            try
            {
                await WebViewer.CoreWebView2.ExecuteScriptAsync($"toggleThinking({JsonSerializer.Serialize(IsThinkingVisible)});");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[WebView] [Exception] UpdateThinking: {ex.Message}");
            }
        }


        /// <summary>
        /// Shows or hides the thinking and tool call panels of the page.
        /// </summary>
        private async Task UpdateThinkingPanel()
        {
            if (!_isInitialized)
                return;

            try
            {
                await WebViewer.CoreWebView2.ExecuteScriptAsync($"setThinkingPanelVisible({JsonSerializer.Serialize(IsThinkingPanelVisible)});");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[WebView] [Exception] UpdateThinkingPanel: {ex.Message}");
            }
        }


        /// <summary>
        /// Shows or hides the buttons on the messages of the page.
        /// </summary>
        private async Task UpdateMessageActions()
        {
            if (!_isInitialized)
                return;

            try
            {
                await WebViewer.CoreWebView2.ExecuteScriptAsync($"setMessageActionsEnabled({JsonSerializer.Serialize(IsMessageActionsEnabled)});");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[WebView] [Exception] UpdateMessageActions: {ex.Message}");
            }
        }


        /// <summary>
        /// Sets whether the page follows new content to the end.
        /// </summary>
        private async Task UpdateAutoScroll()
        {
            if (!_isInitialized)
                return;

            try
            {
                await WebViewer.CoreWebView2.ExecuteScriptAsync($"setAutoScroll({JsonSerializer.Serialize(IsScrollToBottomEnabled)});");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[WebView] [Exception] UpdateAutoScroll: {ex.Message}");
            }
        }


        /// <summary>
        /// Scrolls the text and the page to the end.
        /// </summary>
        private async Task ScrollToEnd()
        {
            ScrollViewerHost.ScrollToBottom();
            if (!_isInitialized)
                return;

            try
            {
                await WebViewer.CoreWebView2.ExecuteScriptAsync("scrollToEnd();");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[WebView] [Exception] ScrollToEnd: {ex.Message}");
            }
        }


        /// <summary>
        /// Loads the HTML page in the WebView and waits for its script to report ready.
        /// </summary>
        /// <returns><c>true</c> if the page is ready; otherwise, <c>false</c>.</returns>
        private async Task<bool> CreateHtmlPageAsync()
        {
            _pageReady = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            try
            {
                // The only navigation the WebView is ever allowed to make
                var htmlContent = MarkdownConverter.BuildEmptyHtml(FontSize, FontFamily);
                _isNavigationAllowed = true;
                WebViewer.NavigateToString(htmlContent);
                return await _pageReady.Task.WaitAsync(TimeSpan.FromSeconds(10));
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[WebView] [Exception] CreateHtmlPageAsync: {ex.Message}");
                return false;
            }
            finally
            {
                _isNavigationAllowed = false;
                _pageReady = null;
            }
        }


        /// <summary>
        /// Creates the WebView and loads the page, called inside the update lock.
        /// </summary>
        private async Task CreateWebViewAsync()
        {
            try
            {
                if (_isInitialized || _isWebViewFailed || Settings == null)
                    return;

                CreateWebView();
                var environment = await GetEnvironmentAsync(Settings);
                var options = environment.CreateCoreWebView2ControllerOptions();
                options.AllowHostInputProcessing = true;
                options.IsInPrivateModeEnabled = true;
                await WebViewer.EnsureCoreWebView2Async(environment, options);
                WebViewer.AllowDrop = false;
                WebViewer.AllowExternalDrop = false;
                WebViewer.CoreWebView2.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
                WebViewer.CoreWebView2.Settings.IsScriptEnabled = true;
                WebViewer.CoreWebView2.Settings.IsWebMessageEnabled = true;
                WebViewer.CoreWebView2.Settings.AreDefaultContextMenusEnabled = true;
                WebViewer.CoreWebView2.Settings.AreDevToolsEnabled = false;
                WebViewer.CoreWebView2.Settings.AreHostObjectsAllowed = false;
                WebViewer.CoreWebView2.Settings.AreDefaultScriptDialogsEnabled = false;
                WebViewer.CoreWebView2.Settings.AreBrowserAcceleratorKeysEnabled = false;
                WebViewer.CoreWebView2.Settings.IsBuiltInErrorPageEnabled = false;
                WebViewer.CoreWebView2.Settings.IsStatusBarEnabled = false;
                WebViewer.CoreWebView2.Settings.IsZoomControlEnabled = false;
                WebViewer.CoreWebView2.Settings.IsSwipeNavigationEnabled = false;
                WebViewer.CoreWebView2.Settings.IsGeneralAutofillEnabled = false;
                WebViewer.CoreWebView2.Settings.IsNonClientRegionSupportEnabled = false;
                WebViewer.CoreWebView2.Settings.IsPasswordAutosaveEnabled = false;
                WebViewer.CoreWebView2.Settings.IsPinchZoomEnabled = false;
                WebViewer.CoreWebView2.Settings.IsReputationCheckingRequired = false;
                WebViewer.CoreWebView2.Settings.HiddenPdfToolbarItems = CoreWebView2PdfToolbarItems.Save | CoreWebView2PdfToolbarItems.SaveAs;
                if (!string.IsNullOrEmpty(Settings.UserAgent))
                    WebViewer.CoreWebView2.Settings.UserAgent = Settings.UserAgent;

                // Handlers are attached before the page loads so nothing is ever unguarded
                WebViewer.NavigationStarting += WebView_NavigationStarting;
                WebViewer.CoreWebView2.FrameNavigationStarting += WebView_FrameNavigationStarting;
                WebViewer.CoreWebView2.NewWindowRequested += WebView_NewWindowRequested;
                WebViewer.CoreWebView2.PermissionRequested += WebView_PermissionRequested;
                WebViewer.CoreWebView2.LaunchingExternalUriScheme += WebView_LaunchingExternalUriScheme;
                WebViewer.CoreWebView2.ContextMenuRequested += WebView_ContextMenuRequested;
                WebViewer.CoreWebView2.WebMessageReceived += WebView_WebMessageReceived;
                WebViewer.CoreWebView2.WebResourceRequested += WebView_WebResourceRequested;
                WebViewer.CoreWebView2.DownloadStarting += WebView_DownloadStarting;
                if (!await CreateHtmlPageAsync())
                    throw new InvalidOperationException("The markdown page failed to load.");

                _isInitialized = true;
                await UpdateThinkingPanel();
                await UpdateMessageActions();
                await UpdateAutoScroll();
            }
            catch (Exception ex)
            {
                // Fall back to the plain text view, a failed WebView is not retried on every update
                Debug.WriteLine($"[WebView] [Exception] CreateWebViewAsync: {ex.Message}");
                _isWebViewFailed = true;
                DestroyWebView();
                UpdateViewVisibility();
            }
        }


        /// <summary>
        /// Creates the WebView2.
        /// </summary>
        private void CreateWebView()
        {
            WebViewer = new WebView2
            {
                SnapsToDevicePixels = true,
                UseLayoutRounding = true,
                DefaultBackgroundColor = GetWebViewBackgroundColor()
            };

            WebViewer.SetBinding(WebView2.ZoomFactorProperty, new Binding("Settings.UIScale"));
            WebViewerContainer.Children.Add(WebViewer);
        }


        /// <summary>
        /// Gets the WebView2 background colour from the current theme.
        /// </summary>
        private Color GetWebViewBackgroundColor()
        {
            if (TryFindResource("WebViewBackgroundColor") is System.Windows.Media.Color color)
                return Color.FromArgb(color.A, color.R, color.G, color.B);

            return Color.FromArgb(0xFF, 0x2D, 0x2D, 0x2D);
        }


        /// <summary>
        /// Destroys the web view.
        /// </summary>
        private void DestroyWebView()
        {
            _isInitialized = false;
            if (WebViewer == null)
                return;

            try
            {
                WebViewer.NavigationStarting -= WebView_NavigationStarting;
                if (WebViewer.CoreWebView2 != null)
                {
                    WebViewer.CoreWebView2.FrameNavigationStarting -= WebView_FrameNavigationStarting;
                    WebViewer.CoreWebView2.NewWindowRequested -= WebView_NewWindowRequested;
                    WebViewer.CoreWebView2.PermissionRequested -= WebView_PermissionRequested;
                    WebViewer.CoreWebView2.LaunchingExternalUriScheme -= WebView_LaunchingExternalUriScheme;
                    WebViewer.CoreWebView2.ContextMenuRequested -= WebView_ContextMenuRequested;
                    WebViewer.CoreWebView2.WebMessageReceived -= WebView_WebMessageReceived;
                    WebViewer.CoreWebView2.WebResourceRequested -= WebView_WebResourceRequested;
                    WebViewer.CoreWebView2.DownloadStarting -= WebView_DownloadStarting;
                    WebViewer.CoreWebView2.Stop();
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[WebView] [Exception] DestroyWebView: {ex.Message}");
            }

            WebViewerContainer.Children.Remove(WebViewer);
            WebViewer.Dispose();
            WebViewer = null;
        }


        /// <summary>
        /// Get WebView environment
        /// </summary>
        private static async Task<CoreWebView2Environment> GetEnvironmentAsync(IUIConfiguration configuration)
        {
            if (_environment != null)
                return _environment;

            await _environmentLock.WaitAsync();
            try
            {
                if (_environment != null)
                    return _environment;

                // The page only ever loads local media, which is answered in WebResourceRequested before the network
                // Everything else is sent to a proxy that does not exist, so nothing leaves the machine
                // This also covers the connection Chromium opens to a link's host before a cancelled navigation is stopped
                var options = new CoreWebView2EnvironmentOptions
                {
                    EnableTrackingPrevention = true,
                    AreBrowserExtensionsEnabled = false,
                    IsCustomCrashReportingEnabled = true,
                    ExclusiveUserDataFolderAccess = true,
                    AllowSingleSignOnUsingOSPrimaryAccount = false,
                    AdditionalBrowserArguments = "--proxy-server=127.0.0.1:1 --proxy-bypass-list=<-loopback>"
                };
                _environment = await CoreWebView2Environment.CreateAsync(userDataFolder: configuration.DirectoryTemp, options: options);
                return _environment;
            }
            finally
            {
                _environmentLock.Release();
            }
        }


        /// <summary>
        /// Handles the DownloadStarting event of the WebView control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="CoreWebView2DownloadStartingEventArgs"/> instance containing the event data.</param>
        private void WebView_DownloadStarting(object sender, CoreWebView2DownloadStartingEventArgs e)
        {
            e.Cancel = true;
            e.Handled = true;
        }


        /// <summary>
        /// Handles the NavigationStarting event of the WebView control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="CoreWebView2NavigationStartingEventArgs"/> instance containing the event data.</param>
        private async void WebView_NavigationStarting(object sender, CoreWebView2NavigationStartingEventArgs e)
        {
            // The page itself is the only navigation allowed
            if (_isNavigationAllowed && !e.IsUserInitiated)
                return;

            // Must be set before the first await, WebView2 reads it when the handler returns
            e.Cancel = true;
            Debug.WriteLine($"[WebView] [NavigationStarting] Cancelled, Uri: {e.Uri}");
            if (e.IsUserInitiated)
                await OpenExternalLinkAsync(e.Uri);
        }


        /// <summary>
        /// Handles the FrameNavigationStarting event of the WebView control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="CoreWebView2NavigationStartingEventArgs"/> instance containing the event data.</param>
        private void WebView_FrameNavigationStarting(object sender, CoreWebView2NavigationStartingEventArgs e)
        {
            e.Cancel = true;
        }


        /// <summary>
        /// Handles the NewWindowRequested event of the WebView control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="CoreWebView2NewWindowRequestedEventArgs"/> instance containing the event data.</param>
        private async void WebView_NewWindowRequested(object sender, CoreWebView2NewWindowRequestedEventArgs e)
        {
            // Must be set before the first await, otherwise WebView2 opens its own popup window
            e.Handled = true;
            Debug.WriteLine($"[WebView] [NewWindowRequested] Cancelled, Uri: {e.Uri}");
            if (e.IsUserInitiated)
                await OpenExternalLinkAsync(e.Uri);
        }


        /// <summary>
        /// Handles the PermissionRequested event of the WebView control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="CoreWebView2PermissionRequestedEventArgs"/> instance containing the event data.</param>
        private void WebView_PermissionRequested(object sender, CoreWebView2PermissionRequestedEventArgs e)
        {
            e.State = CoreWebView2PermissionState.Deny;
            e.SavesInProfile = false;
            e.Handled = true;
        }


        /// <summary>
        /// Handles the LaunchingExternalUriScheme event of the WebView control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="CoreWebView2LaunchingExternalUriSchemeEventArgs"/> instance containing the event data.</param>
        private void WebView_LaunchingExternalUriScheme(object sender, CoreWebView2LaunchingExternalUriSchemeEventArgs e)
        {
            e.Cancel = true;
        }


        /// <summary>
        /// Opens a web link in the default browser, after the user has confirmed it. A link to a local file shows the file in its folder, the file itself is never opened.
        /// </summary>
        /// <param name="url">The URL.</param>
        private async Task OpenExternalLinkAsync(string url)
        {
            try
            {
                if (MarkdownConverter.IsFileUrl(url))
                {
                    if (TryGetSavedFile(url, out var filename))
                        Process.Start(new ProcessStartInfo { FileName = "explorer.exe", Arguments = $"/select,\"{filename}\"", UseShellExecute = false });
                    return;
                }

                if (Settings == null || !MarkdownConverter.IsExternalUrl(url))
                    return;

                var link = new Uri(url).AbsoluteUri;
                if (!Settings.IsExternalLinksAcknowledged)
                {
                    // The status bar is disabled, so the dialog is the only place the destination is shown
                    var linkText = link.Length > 300 ? string.Concat(link.AsSpan(0, 300), "...") : link;
                    var dialogResult = await DialogService.ShowMessageAsync(Default.ExternalLink, $"{Default.ExternalLinkWarning}\n\n{linkText}", TensorStack.WPF.Dialogs.MessageDialogType.YesNo, TensorStack.WPF.Dialogs.MessageBoxIconType.Warning, TensorStack.WPF.Dialogs.MessageBoxStyleType.Warning, true);
                    Settings.IsExternalLinksAcknowledged = dialogResult.DontAskAgain;
                    if (!dialogResult)
                        return;

                    Settings.IsExternalLinksEnabled = true;
                }

                if (Settings.IsExternalLinksEnabled)
                    URL.NavigateToUrl(link);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[WebView] [Exception] OpenExternalLinkAsync: {ex.Message}");
            }
        }


        /// <summary>
        /// Gets the file a file link points to. A link holds a file name only and is resolved inside the workspace directory of the settings, so a link written by a model can not reach any other file.
        /// </summary>
        /// <param name="url">The URL of the file link.</param>
        /// <param name="filename">The filename.</param>
        /// <returns><c>true</c> if the link points to a saved file; otherwise, <c>false</c>.</returns>
        private bool TryGetSavedFile(string url, out string filename)
        {
            filename = null;
            var directory = Settings?.DirectoryWorkspace;
            if (string.IsNullOrEmpty(directory) || !MarkdownConverter.TryGetFileName(url, out var name))
                return false;

            var path = Path.Combine(directory, name);
            if (!File.Exists(path))
                return false;

            filename = path;
            return true;
        }


        /// <summary>
        /// Opens the local file of a file link with its default application, a file type that is blocked in the settings is not opened.
        /// </summary>
        /// <param name="url">The URL of the file link.</param>
        private async Task OpenFileAsync(string url)
        {
            if (!TryGetSavedFile(url, out var filename))
                return;

            var fileType = Path.GetExtension(filename).TrimStart('.');
            var blockedFileTypes = (Settings.BlockedFileTypes ?? string.Empty).Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (blockedFileTypes.Any(x => string.Equals(x.TrimStart('*', '.'), fileType, StringComparison.OrdinalIgnoreCase)))
            {
                await DialogService.ShowMessageAsync(Default.FileBlocked, string.Format(Default.FileBlockedMessage, fileType.ToUpperInvariant()), TensorStack.WPF.Dialogs.MessageDialogType.Ok, TensorStack.WPF.Dialogs.MessageBoxIconType.Warning, TensorStack.WPF.Dialogs.MessageBoxStyleType.Warning);
                return;
            }

            Process.Start(new ProcessStartInfo(filename) { UseShellExecute = true });
        }


        /// <summary>
        /// Handles the WebResourceRequested event of the WebView control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="CoreWebView2WebResourceRequestedEventArgs"/> instance containing the event data.</param>
        private void WebView_WebResourceRequested(object sender, CoreWebView2WebResourceRequestedEventArgs e)
        {
            // Every request is answered here, nothing is passed on to the network
            var environment = WebViewer.CoreWebView2.Environment;
            try
            {
                // Local media
                var isMedia = e.ResourceContext == CoreWebView2WebResourceContext.Image || e.ResourceContext == CoreWebView2WebResourceContext.Media;
                var filename = default(string);
                var isSavedImage = isMedia && TryGetSavedFile(e.Request.Uri, out filename) && MarkdownConverter.GetResourceContentType(filename).StartsWith("image/", StringComparison.Ordinal);
                if (!isSavedImage && (!isMedia || !MarkdownConverter.TryGetResourcePath(e.Request.Uri, out filename)))
                {
                    Debug.WriteLine($"[WebView] [WebResourceRequested] Blocked, Uri: {e.Request.Uri}");
                    e.Response = environment.CreateWebResourceResponse(null, 403, "Forbidden", "Content-Type: text/plain");
                    return;
                }

                if (!File.Exists(filename))
                {
                    e.Response = environment.CreateWebResourceResponse(null, 404, "Not Found", "Content-Type: text/plain");
                    return;
                }

                // Response
                var fileStream = new FileStream(filename, FileMode.Open, FileAccess.Read, FileShare.Read);
                var disposableStream = new AutoDisposeStream(fileStream);
                e.Response = environment.CreateWebResourceResponse(disposableStream, 200, "OK", $"Content-Type: {MarkdownConverter.GetResourceContentType(filename)}");
                e.Response.Headers.AppendHeader("X-Content-Type-Options", "nosniff");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[WebView] [Exception] WebResourceRequested: {ex.Message}");
                e.Response = environment.CreateWebResourceResponse(null, 404, "Not Found", "Content-Type: text/plain");
            }
        }


        /// <summary>
        /// Handles the WebMessageReceived event of the WebView control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="CoreWebView2WebMessageReceivedEventArgs"/> instance containing the event data.</param>
        private async void WebView_WebMessageReceived(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            try
            {
                var webMessage = Serializer.Deserialize<WebMessage>(e.WebMessageAsJson);
                if (webMessage == null)
                    return;

                if (webMessage.Type == WebMessageType.Ready)
                {
                    _pageReady?.TrySetResult(true);
                }
                else if (webMessage.Type == WebMessageType.Thinking)
                {
                    IsThinkingVisible = !IsThinkingVisible;
                }
                else if (webMessage.Type == WebMessageType.Clipboard)
                {
                    if (!string.IsNullOrEmpty(webMessage.Clipboard))
                    {
                        await ClipboardManager.SetTextAsync(webMessage.Clipboard.Trim());
                    }
                }
                else if (webMessage.Type == WebMessageType.FileCopy)
                {
                    if (TryGetSavedFile(webMessage.File, out var filename))
                        await ClipboardManager.SetTextAsync(filename);
                }
                else if (webMessage.Type == WebMessageType.FileOpen)
                {
                    await OpenFileAsync(webMessage.File);
                }
                else if (webMessage.Type == WebMessageType.CodeSave)
                {
                    await SaveCodeAsync(webMessage.Content, webMessage.Extension);
                }
                else if (webMessage.Type == WebMessageType.MessageAction)
                {
                    if (IsMessageActionsEnabled && IsInputEnabled && !string.IsNullOrEmpty(webMessage.Action))
                        MessageAction?.Invoke(this, new MarkdownMessageAction(webMessage.Action, webMessage.Index));
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[WebView] [Exception] WebMessageReceived: {ex.Message}");
            }
        }


        /// <summary>
        /// Handles the ContextMenuRequested event of the WebView control.
        /// </summary>
        /// <param name="sender">The source of the event.</param>
        /// <param name="e">The <see cref="CoreWebView2ContextMenuRequestedEventArgs"/> instance containing the event data.</param>
        private void WebView_ContextMenuRequested(object sender, CoreWebView2ContextMenuRequestedEventArgs e)
        {
            if (!IsContextMenuEnabled)
            {
                e.Handled = true;
                return;
            }

            // Browser items, only the allowed commands are kept
            var menuItems = new List<CoreWebView2ContextMenuItem>();
            for (int i = 0; i < e.MenuItems.Count; i++)
            {
                var browserItem = e.MenuItems[i];
                if (browserItem.Kind == CoreWebView2ContextMenuItemKind.Command && _allowedContextMenuItems.Contains(browserItem.Name))
                    menuItems.Add(browserItem);
            }

            if (e.ContextMenuTarget.Kind == CoreWebView2ContextMenuTargetKind.Page)
            {
                var labelWidth = GetMenuLabelWidth(Default.Copy, Default.SaveAs, Default.CopyText, Default.CopyResponse, Default.CopyThinking, Default.CopyHtml, Default.CopyResponseHtml, Default.CopyThinkingHtml);
                var menuItemCopy = CreateMenuItem(Default.Copy, "Ctrl+C", labelWidth, false, default);
                var menuItemSave = CreateMenuItem(Default.SaveAs, "Ctrl+S", labelWidth, IsInputEnabled, SaveAsync);
                var menuItemCopyAll = CreateMenuItem(Default.CopyText, "Ctrl+A", labelWidth, IsInputEnabled, CopyAsync);
                var menuItemResponse = CreateMenuItem(Default.CopyResponse, "Ctrl+R", labelWidth, IsInputEnabled, CopyResponseAsync);
                var menuItemThinking = CreateMenuItem(Default.CopyThinking, "Ctrl+T", labelWidth, IsInputEnabled, CopyThinkingAsync);
                var menuItemCopyAllHtml = CreateMenuItem(Default.CopyHtml, "Ctrl+Shift+A", labelWidth, IsInputEnabled, CopyAsync, true);
                var menuItemResponseHtml = CreateMenuItem(Default.CopyResponseHtml, "Ctrl+Shift+R", labelWidth, IsInputEnabled, CopyResponseAsync, true);
                var menuItemThinkingHtml = CreateMenuItem(Default.CopyThinkingHtml, "Ctrl+Shift+T", labelWidth, IsInputEnabled, CopyThinkingAsync, true);
                menuItems.Insert(0, menuItemCopy);
                menuItems.Insert(1, menuItemSave);
                menuItems.Add(menuItemCopyAll);
                menuItems.Add(menuItemResponse);
                menuItems.Add(menuItemThinking);
                menuItems.Add(WebViewer.CoreWebView2.Environment.CreateContextMenuItem(null, null, CoreWebView2ContextMenuItemKind.Separator));
                menuItems.Add(menuItemCopyAllHtml);
                menuItems.Add(menuItemResponseHtml);
                menuItems.Add(menuItemThinkingHtml);
            }

            // Nothing left to show
            if (menuItems.Count == 0)
            {
                e.Handled = true;
                return;
            }

            e.MenuItems.Clear();
            foreach (var menuItem in menuItems)
                e.MenuItems.Add(menuItem);
        }


        /// <summary>
        /// Creates the menu item.
        /// </summary>
        /// <param name="label">The label.</param>
        /// <param name="shortcut">The shortcut text shown after the label.</param>
        /// <param name="labelWidth">The width the label is padded to before the shortcut.</param>
        /// <param name="isEnabled">if set to <c>true</c> [is enabled].</param>
        /// <param name="clickFunction">The click function.</param>
        /// <param name="clickArg">The argument passed to the click function.</param>
        private CoreWebView2ContextMenuItem CreateMenuItem(string label, string shortcut, double labelWidth, bool isEnabled = true, Func<bool, Task> clickFunction = default, bool clickArg = false)
        {
            var paddingCount = (int)Math.Max(1, Math.Round((labelWidth - MeasureMenuText(label)) / MeasureMenuText(" ")));
            var menuLabel = string.Concat(label, new string(' ', paddingCount), shortcut);
            var menuItem = WebViewer.CoreWebView2.Environment.CreateContextMenuItem(menuLabel, null, CoreWebView2ContextMenuItemKind.Command);
            menuItem.IsEnabled = isEnabled;
            if (clickFunction != null)
            {
                menuItem.CustomItemSelected += async (s, args) => await clickFunction(clickArg);
            }
            return menuItem;
        }


        /// <summary>
        /// Gets the width menu labels are padded to so their shortcuts line up.
        /// </summary>
        /// <param name="labels">The menu labels.</param>
        private double GetMenuLabelWidth(params string[] labels)
        {
            return labels.Max(label => MeasureMenuText(label)) + MeasureMenuText("        ");
        }


        /// <summary>
        /// Measures the width of the text in the system menu font.
        /// </summary>
        /// <param name="text">The text.</param>
        private double MeasureMenuText(string text)
        {
            var typeface = new System.Windows.Media.Typeface(System.Windows.SystemFonts.MenuFontFamily, System.Windows.SystemFonts.MenuFontStyle, System.Windows.SystemFonts.MenuFontWeight, FontStretches.Normal);
            var formattedText = new System.Windows.Media.FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, System.Windows.SystemFonts.MenuFontSize, System.Windows.Media.Brushes.Black, System.Windows.Media.VisualTreeHelper.GetDpi(this).PixelsPerDip);
            return formattedText.WidthIncludingTrailingWhitespace;
        }

        private record WebMessage(WebMessageType Type, string Clipboard, string File, string Content, string Extension, string Action, int Index);
        public enum WebMessageType
        {
            Clipboard = 0,
            Thinking = 1,
            Ready = 2,
            FileCopy = 3,
            FileOpen = 4,
            CodeSave = 5,
            MessageAction = 6
        }
    }


    /// <summary>
    /// A button pressed on a message of a conversation.
    /// </summary>
    /// <param name="Action">The action: copy, retry or edit.</param>
    /// <param name="Index">The index of the message among the messages of its role, retry and copy count answers and edit counts user messages.</param>
    public sealed record MarkdownMessageAction(string Action, int Index);
}