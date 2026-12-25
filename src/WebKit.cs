// Hosts the WebKit engine (WebKit2.dll, C API) as a WPF element. One WebView = one tab.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;

static class WK
{
    const string D = "WebKit2.dll";
    [StructLayout(LayoutKind.Sequential)] public struct Rect { public int Left, Top, Right, Bottom; }

    [DllImport(D)] public static extern IntPtr WKRetain(IntPtr o);
    [DllImport(D)] public static extern void WKRelease(IntPtr o);
    [DllImport(D)] static extern IntPtr WKStringCreateWithUTF8CString(byte[] s);
    [DllImport(D)] static extern UIntPtr WKStringGetMaximumUTF8CStringSize(IntPtr s);
    [DllImport(D)] static extern UIntPtr WKStringGetUTF8CString(IntPtr s, byte[] buffer, UIntPtr size);
    [DllImport(D)] static extern IntPtr WKURLCreateWithUTF8CString(byte[] s);
    [DllImport(D)] static extern IntPtr WKURLCopyString(IntPtr url);
    [DllImport(D)] public static extern IntPtr WKArrayCreate(IntPtr[] values, UIntPtr count);

    [DllImport(D)] public static extern IntPtr WKContextConfigurationCreate();
    [DllImport(D)] public static extern IntPtr WKContextCreateWithConfiguration(IntPtr conf);
    [DllImport(D)] public static extern IntPtr WKWebsiteDataStoreConfigurationCreate();
    [DllImport(D)] public static extern IntPtr WKWebsiteDataStoreCreateWithConfiguration(IntPtr conf);
    [DllImport(D)] public static extern void WKWebsiteDataStoreEnableDefaultNetworkProxySettings(IntPtr store);
    [DllImport(D)] public static extern void WKWebsiteDataStoreEnableCustomNetworkProxySettings(IntPtr store, IntPtr proxy, IntPtr except);
    [DllImport(D)] public static extern void WKContextSetPrewarmsProcessesAutomatically(IntPtr context, [MarshalAs(UnmanagedType.I1)] bool on);
    [DllImport(D)] public static extern void WKWebsiteDataStoreConfigurationSetGeneralStorageDirectory(IntPtr c, IntPtr path);
    [DllImport(D)] public static extern void WKWebsiteDataStoreConfigurationSetNetworkCacheDirectory(IntPtr c, IntPtr path);
    [DllImport(D)] public static extern void WKWebsiteDataStoreConfigurationSetCookieStorageFile(IntPtr c, IntPtr path);
    [DllImport(D)] public static extern void WKWebsiteDataStoreConfigurationSetLocalStorageDirectory(IntPtr c, IntPtr path);
    [DllImport(D)] public static extern void WKWebsiteDataStoreConfigurationSetIndexedDBDatabaseDirectory(IntPtr c, IntPtr path);
    [DllImport(D)] public static extern void WKWebsiteDataStoreConfigurationSetWebSQLDatabaseDirectory(IntPtr c, IntPtr path);
    [DllImport(D)] public static extern void WKWebsiteDataStoreConfigurationSetCacheStorageDirectory(IntPtr c, IntPtr path);
    [DllImport(D)] public static extern void WKWebsiteDataStoreConfigurationSetServiceWorkerRegistrationDirectory(IntPtr c, IntPtr path);
    [DllImport(D)] public static extern void WKWebsiteDataStoreConfigurationSetResourceLoadStatisticsDirectory(IntPtr c, IntPtr path);
    [DllImport(D)] public static extern void WKWebsiteDataStoreConfigurationSetMediaKeysStorageDirectory(IntPtr c, IntPtr path);

    [DllImport(D)] public static extern IntPtr WKPageConfigurationCreate();
    [DllImport(D)] public static extern void WKPageConfigurationSetContext(IntPtr c, IntPtr context);
    [DllImport(D)] public static extern void WKPageConfigurationSetWebsiteDataStore(IntPtr c, IntPtr store);

    [DllImport(D)] public static extern IntPtr WKViewCreate(Rect rect, IntPtr pageConfiguration, IntPtr parent);
    [DllImport(D)] public static extern IntPtr WKViewGetWindow(IntPtr view);
    [DllImport(D)] public static extern IntPtr WKViewGetPage(IntPtr view);
    [DllImport(D)] public static extern void WKViewSetIsInWindow(IntPtr view, [MarshalAs(UnmanagedType.I1)] bool isIn);

    [DllImport(D)] public static extern void WKPageSetPageStateClient(IntPtr page, ref StateClient c);
    [DllImport(D)] public static extern void WKPageSetPageNavigationClient(IntPtr page, ref NavigationClient c);
    [DllImport(D)] public static extern void WKPageSetPageUIClient(IntPtr page, ref UIClient c);
    [DllImport(D)] public static extern void WKPageSetCustomUserAgent(IntPtr page, IntPtr s);
    [DllImport(D)] public static extern void WKPageLoadURL(IntPtr page, IntPtr url);
    [DllImport(D)] public static extern void WKPageLoadHTMLString(IntPtr page, IntPtr html, IntPtr baseUrl);
    [DllImport(D)] public static extern void WKPageLoadAlternateHTMLString(IntPtr page, IntPtr html, IntPtr baseUrl, IntPtr unreachableUrl);
    [DllImport(D)] public static extern void WKPageReload(IntPtr page);
    [DllImport(D)] public static extern void WKPageForceRepaint(IntPtr page, IntPtr context, Repainted done);
    [DllImport(D)] public static extern void WKPageStopLoading(IntPtr page);
    [DllImport(D)] public static extern void WKPageGoBack(IntPtr page);
    [DllImport(D)] public static extern void WKPageGoForward(IntPtr page);
    [DllImport(D)] [return: MarshalAs(UnmanagedType.I1)] public static extern bool WKPageCanGoBack(IntPtr page);
    [DllImport(D)] [return: MarshalAs(UnmanagedType.I1)] public static extern bool WKPageCanGoForward(IntPtr page);
    [DllImport(D)] public static extern double WKPageGetEstimatedProgress(IntPtr page);
    [DllImport(D)] public static extern double WKPageGetPageZoomFactor(IntPtr page);
    [DllImport(D)] public static extern void WKPageSetPageZoomFactor(IntPtr page, double zoom);
    [DllImport(D)] public static extern IntPtr WKPageCopyTitle(IntPtr page);
    [DllImport(D)] public static extern IntPtr WKPageCopyActiveURL(IntPtr page);
    [DllImport(D)] public static extern IntPtr WKPageCopyCommittedURL(IntPtr page);
    [DllImport(D)] public static extern void WKPageEvaluateJavaScriptInMainFrame(IntPtr page, IntPtr script, IntPtr context, ScriptDone done);

    [DllImport(D)] public static extern IntPtr WKGetTypeID(IntPtr o);
    [DllImport(D)] public static extern IntPtr WKStringGetTypeID();

    [DllImport(D)] public static extern void WKPageSetPageFindClient(IntPtr page, ref FindClient c);
    [DllImport(D)] public static extern void WKPageFindString(IntPtr page, IntPtr s, uint options, uint max);
    [DllImport(D)] public static extern void WKPageHideFindUI(IntPtr page);

    [DllImport(D)] public static extern void WKPageConfigurationSetUserContentController(IntPtr c, IntPtr controller);
    [DllImport(D)] public static extern IntPtr WKUserContentControllerCreate();
    [DllImport(D)] public static extern void WKUserContentControllerAddUserScript(IntPtr controller, IntPtr script);
    [DllImport(D)] public static extern IntPtr WKUserScriptCreateWithSource(IntPtr source, int atEnd, [MarshalAs(UnmanagedType.I1)] bool mainFrameOnly);

    [DllImport(D)] public static extern IntPtr WKAuthenticationChallengeGetDecisionListener(IntPtr challenge);
    [DllImport(D)] public static extern IntPtr WKAuthenticationChallengeGetProtectionSpace(IntPtr challenge);
    [DllImport(D)] public static extern int WKAuthenticationChallengeGetPreviousFailureCount(IntPtr challenge);
    [DllImport(D)] public static extern int WKProtectionSpaceGetAuthenticationScheme(IntPtr space);
    [DllImport(D)] public static extern int WKProtectionSpaceGetServerType(IntPtr space);
    [DllImport(D)] public static extern IntPtr WKProtectionSpaceCopyHost(IntPtr space);
    [DllImport(D)] public static extern IntPtr WKProtectionSpaceCopyRealm(IntPtr space);
    [DllImport(D)] public static extern IntPtr WKCredentialCreate(IntPtr user, IntPtr password, int persistence);
    [DllImport(D)] public static extern void WKAuthenticationDecisionListenerUseCredential(IntPtr l, IntPtr credential);
    [DllImport(D)] public static extern void WKAuthenticationDecisionListenerRejectProtectionSpaceAndContinue(IntPtr l);

    [DllImport(D)] public static extern IntPtr WKNavigationActionCopyTargetFrameInfo(IntPtr action);
    [DllImport(D)] public static extern IntPtr WKNavigationActionCopyRequest(IntPtr action);
    [DllImport(D)] [return: MarshalAs(UnmanagedType.I1)] public static extern bool WKNavigationActionShouldPerformDownload(IntPtr action);
    [DllImport(D)] [return: MarshalAs(UnmanagedType.I1)] public static extern bool WKFrameInfoGetIsMainFrame(IntPtr frame);
    [DllImport(D)] public static extern IntPtr WKURLRequestCopyURL(IntPtr request);
    [DllImport(D)] public static extern void WKFramePolicyListenerIgnore(IntPtr listener);

    [DllImport(D)] [return: MarshalAs(UnmanagedType.I1)] public static extern bool WKNavigationResponseCanShowMIMEType(IntPtr response);
    [DllImport(D)] public static extern void WKFramePolicyListenerUse(IntPtr listener);
    [DllImport(D)] public static extern void WKFramePolicyListenerDownload(IntPtr listener);
    [DllImport(D)] public static extern int WKErrorGetErrorCode(IntPtr error);
    [DllImport(D)] public static extern IntPtr WKErrorCopyDomain(IntPtr error);
    [DllImport(D)] public static extern IntPtr WKErrorCopyFailingURL(IntPtr error);
    [DllImport(D)] public static extern IntPtr WKErrorCopyLocalizedDescription(IntPtr error);
    [DllImport(D)] public static extern IntPtr WKSecurityOriginCopyHost(IntPtr origin);
    [DllImport(D)] public static extern IntPtr WKSecurityOriginCopyProtocol(IntPtr origin);
    [DllImport(D)] public static extern ushort WKSecurityOriginGetPort(IntPtr origin);
    [DllImport(D)] public static extern IntPtr WKFrameInfoCopySecurityOrigin(IntPtr frame);
    [DllImport(D)] public static extern IntPtr WKNavigationResponseCopyFrameInfo(IntPtr response);
    [DllImport(D)] public static extern IntPtr WKURLResponseCopyURL(IntPtr response);
    [DllImport(D)] public static extern void WKContextSetClient(IntPtr context, ref ContextClient c);
    [DllImport(D)] public static extern void WKPageRunJavaScriptAlertResultListenerCall(IntPtr l);
    [DllImport(D)] public static extern void WKPageRunJavaScriptConfirmResultListenerCall(IntPtr l, [MarshalAs(UnmanagedType.I1)] bool ok);
    [DllImport(D)] public static extern void WKPageRunJavaScriptPromptResultListenerCall(IntPtr l, IntPtr result);
    [DllImport(D)] [return: MarshalAs(UnmanagedType.I1)] public static extern bool WKOpenPanelParametersGetAllowsMultipleFiles(IntPtr p);
    [DllImport(D)] public static extern void WKOpenPanelResultListenerChooseFiles(IntPtr l, IntPtr urls, IntPtr mimeTypes);
    [DllImport(D)] public static extern void WKOpenPanelResultListenerCancel(IntPtr l);
    [DllImport(D)] public static extern void WKDownloadSetClient(IntPtr download, ref DownloadClient c);
    [DllImport(D)] public static extern void WKDownloadCancel(IntPtr download, IntPtr context, Cancelled done);
    [DllImport(D)] public static extern IntPtr WKDownloadCopyRequest(IntPtr download);
    [DllImport(D)] public static extern IntPtr WKNavigationResponseCopyResponse(IntPtr response);
    [DllImport(D)] public static extern IntPtr WKURLResponseCopyMIMEType(IntPtr response);
    [DllImport(D)] public static extern uint WKURLResponseGetExpectedContentLength(IntPtr response);
    [DllImport(D)] public static extern int WKURLResponseHTTPStatusCode(IntPtr response);
    [DllImport(D)] [return: MarshalAs(UnmanagedType.I1)] public static extern bool WKURLResponseIsAttachment(IntPtr response);

    [DllImport(D)] public static extern IntPtr WKPageConfigurationGetPreferences(IntPtr c);
    [DllImport(D)] public static extern void WKPreferencesSetJavaScriptMarkupEnabled(IntPtr p, [MarshalAs(UnmanagedType.I1)] bool on);
    [DllImport(D)] public static extern void WKPreferencesSetMediaCapabilitiesEnabled(IntPtr p, [MarshalAs(UnmanagedType.I1)] bool on);
    [DllImport(D)] public static extern void WKPreferencesSetMinimumFontSize(IntPtr p, uint size);
    [DllImport(D)] public static extern void WKPreferencesSetTabsToLinks(IntPtr p, [MarshalAs(UnmanagedType.I1)] bool on);
    [DllImport(D)] public static extern void WKPreferencesSetDefaultTextEncodingName(IntPtr p, IntPtr name);
    [DllImport(D)] public static extern void WKPreferencesSetDeveloperExtrasEnabled(IntPtr p, [MarshalAs(UnmanagedType.I1)] bool on);
    [DllImport(D)] public static extern void WKPreferencesSetHiddenPageCSSAnimationSuspensionEnabled(IntPtr p, [MarshalAs(UnmanagedType.I1)] bool on);
    [DllImport(D)] public static extern void WKPreferencesSetHiddenPageDOMTimerThrottlingEnabled(IntPtr p, [MarshalAs(UnmanagedType.I1)] bool on);
    [DllImport(D)] public static extern void WKPreferencesSetStorageBlockingPolicy(IntPtr p, uint policy);
    [DllImport(D)] public static extern void WKPreferencesSetExperimentalFeatureForKey(IntPtr p, [MarshalAs(UnmanagedType.I1)] bool on, IntPtr key);
    [DllImport(D)] public static extern IntPtr WKPreferencesCopyExperimentalFeatures(IntPtr p);
    [DllImport(D)] public static extern IntPtr WKFeatureCopyKey(IntPtr f);
    [DllImport(D)] public static extern IntPtr WKFeatureCopyName(IntPtr f);
    [DllImport(D)] public static extern IntPtr WKFeatureCopyDetails(IntPtr f);
    [DllImport(D)] [return: MarshalAs(UnmanagedType.I1)] public static extern bool WKFeatureDefaultValue(IntPtr f);
    [DllImport(D)] [return: MarshalAs(UnmanagedType.I1)] public static extern bool WKFeatureIsHidden(IntPtr f);
    [DllImport(D)] public static extern UIntPtr WKArrayGetSize(IntPtr a);
    [DllImport(D)] public static extern IntPtr WKArrayGetItemAtIndex(IntPtr a, UIntPtr i);
    [DllImport(D)] public static extern void WKUserContentControllerRemoveAllUserScripts(IntPtr controller);
    [DllImport(D)] public static extern void WKUserContentControllerAddScriptMessageHandler(IntPtr controller, IntPtr name, Message handler, IntPtr context);
    [DllImport(D)] public static extern IntPtr WKScriptMessageGetBody(IntPtr message);
    [DllImport(D)] public static extern void WKCompletionListenerComplete(IntPtr listener, IntPtr result);
    [DllImport(D)] public static extern void WKContextRegisterURLSchemeAsSecure(IntPtr context, IntPtr scheme);
    [DllImport(D)] public static extern void WKContextRegisterURLSchemeAsBypassingContentSecurityPolicy(IntPtr context, IntPtr scheme);
    [DllImport(D)] static extern UIntPtr WKStringGetLength(IntPtr s);
    [DllImport(D, CharSet = CharSet.Unicode)] static extern UIntPtr WKStringGetCharacters(IntPtr s, [Out] char[] buffer, UIntPtr length);
    [DllImport(D)] public static extern void WKPageCallAsyncJavaScriptWithoutUserGesture(IntPtr page, IntPtr script, IntPtr arguments, IntPtr frame, IntPtr context, ScriptDone done);
    [DllImport(D)] public static extern IntPtr WKPageGetInspector(IntPtr page);
    [DllImport(D)] public static extern void WKInspectorShow(IntPtr inspector);
    [DllImport(D)] public static extern IntPtr WKWebsitePoliciesCreate();
    [DllImport(D)] public static extern void WKWebsitePoliciesSetAutoplayPolicy(IntPtr p, int policy);
    [DllImport(D)] public static extern void WKFramePolicyListenerUseWithPolicies(IntPtr listener, IntPtr policies);
    [DllImport(D)] public static extern uint WKNavigationActionGetNavigationType(IntPtr action);
    [DllImport(D)] [return: MarshalAs(UnmanagedType.I1)] public static extern bool WKNavigationActionHasUnconsumedUserGesture(IntPtr action);
    [DllImport(D)] public static extern void WKWebsiteDataStoreSetResourceLoadStatisticsEnabled(IntPtr store, [MarshalAs(UnmanagedType.I1)] bool on);
    [DllImport(D)] public static extern IntPtr WKWebsiteDataStoreGetHTTPCookieStore(IntPtr store);
    [DllImport(D)] public static extern void WKHTTPCookieStoreSetHTTPCookieAcceptPolicy(IntPtr cookies, uint policy, IntPtr context, Done done);
    [DllImport(D)] public static extern void WKHTTPCookieStoreDeleteAllCookies(IntPtr cookies, IntPtr context, Done done);
    [DllImport(D)] public static extern void WKWebsiteDataStoreStatisticsClearThroughWebsiteDataRemoval(IntPtr store, IntPtr context, Done done);
    [DllImport(D)] public static extern void WKWebsiteDataStoreClearStorage(IntPtr store, IntPtr context, Done done);
    [DllImport(D)] public static extern void WKWebsiteDataStoreRemoveNetworkCache(IntPtr store, IntPtr context, Done done);
    [DllImport(D)] public static extern void WKWebsiteDataStoreRemoveMemoryCaches(IntPtr store, IntPtr context, Done done);

    public delegate void ScriptDone(IntPtr result, IntPtr error, IntPtr context);
    public delegate void Changed(IntPtr tab);
    public delegate void Message(IntPtr message, IntPtr reply, IntPtr context);
    public delegate void ContextEvent(IntPtr context, IntPtr info);
    public delegate void PageEvent(IntPtr page, IntPtr tab);
    public delegate IntPtr CreatePage(IntPtr page, IntPtr configuration, IntPtr action, IntPtr features, IntPtr tab);
    public delegate void Dialog(IntPtr page, IntPtr message, IntPtr frame, IntPtr origin, IntPtr listener, IntPtr tab);
    public delegate void Prompt(IntPtr page, IntPtr message, IntPtr initial, IntPtr frame, IntPtr origin, IntPtr listener, IntPtr tab);
    public delegate void OpenPanel(IntPtr page, IntPtr frame, IntPtr parameters, IntPtr listener, IntPtr tab);
    public delegate void Found(IntPtr page, IntPtr text, uint count, IntPtr tab);
    public delegate void NotFound(IntPtr page, IntPtr text, IntPtr tab);
    public delegate void DecideAction(IntPtr page, IntPtr action, IntPtr listener, IntPtr userData, IntPtr tab);
    public delegate void Challenge(IntPtr page, IntPtr challenge, IntPtr tab);
    public delegate void DecideResponse(IntPtr page, IntPtr response, IntPtr listener, IntPtr userData, IntPtr tab);
    public delegate void Failed(IntPtr page, IntPtr navigation, IntPtr error, IntPtr userData, IntPtr tab);
    public delegate void BecameDownload(IntPtr page, IntPtr source, IntPtr download, IntPtr tab);
    public delegate void MenuDownload(IntPtr page, IntPtr download, IntPtr tab);
    public delegate IntPtr Destination(IntPtr download, IntPtr response, IntPtr suggested, IntPtr tab);
    public delegate void Wrote(IntPtr download, long bytes, long total, long expected, IntPtr tab);
    public delegate void DownloadDone(IntPtr download, IntPtr tab);
    public delegate void Cancelled(IntPtr resumeData, IntPtr download);
    public delegate void Done(IntPtr context);
    public delegate void Repainted(IntPtr error, IntPtr tab);
    public delegate void Navigated(IntPtr page, IntPtr navigation, IntPtr userData, IntPtr tab);
    public delegate void DownloadFailed(IntPtr download, IntPtr error, IntPtr resumeData, IntPtr tab);

    // Struct layouts follow the headers of WebKit 89ba57fa: 16-byte base, then one pointer per callback.
    [StructLayout(LayoutKind.Explicit, Size = 16 + 8 * 21)]
    public struct StateClient
    {
        [FieldOffset(0)] public int Version;
        [FieldOffset(8)] public IntPtr Info;
        [FieldOffset(16 + 8 * 1)] public Changed Loading;
        [FieldOffset(16 + 8 * 3)] public Changed Title;
        [FieldOffset(16 + 8 * 5)] public Changed Url;
        [FieldOffset(16 + 8 * 9)] public Changed Progress;
        [FieldOffset(16 + 8 * 11)] public Changed Back;
        [FieldOffset(16 + 8 * 13)] public Changed Forward;
    }
    [StructLayout(LayoutKind.Explicit, Size = 16 + 8 * 27)]
    public struct NavigationClient // V3
    {
        [FieldOffset(0)] public int Version;
        [FieldOffset(8)] public IntPtr Info;
        [FieldOffset(16 + 8 * 0)] public DecideAction Action;
        [FieldOffset(16 + 8 * 1)] public DecideResponse Response;
        [FieldOffset(16 + 8 * 5)] public Failed FailedProvisional;
        [FieldOffset(16 + 8 * 6)] public Navigated Committed;
        [FieldOffset(16 + 8 * 7)] public Navigated Finished;
        [FieldOffset(16 + 8 * 14)] public Challenge Challenge;
        [FieldOffset(16 + 8 * 24)] public BecameDownload ActionDownload;
        [FieldOffset(16 + 8 * 25)] public BecameDownload ResponseDownload;
        [FieldOffset(16 + 8 * 26)] public MenuDownload MenuDownload;
    }
    [StructLayout(LayoutKind.Explicit, Size = 16 + 8 * 62)]
    public struct UIClient // V6
    {
        [FieldOffset(0)] public int Version;
        [FieldOffset(8)] public IntPtr Info;
        [FieldOffset(16 + 8 * 2)] public PageEvent Close;
        [FieldOffset(16 + 8 * 28)] public OpenPanel OpenPanel;
        [FieldOffset(16 + 8 * 57)] public CreatePage CreatePage;
        [FieldOffset(16 + 8 * 58)] public Dialog Alert;
        [FieldOffset(16 + 8 * 59)] public Dialog Confirm;
        [FieldOffset(16 + 8 * 60)] public Prompt Prompt;
    }
    [StructLayout(LayoutKind.Sequential)]
    public struct ContextClient { public int Version; public IntPtr Info, PlugIns; public ContextEvent NetworkCrashed; public IntPtr PlugIn; } // V0
    [StructLayout(LayoutKind.Sequential)]
    public struct FindClient { public int Version; public IntPtr Info; public Found Found; public NotFound NotFound; public IntPtr Counted; }
    [StructLayout(LayoutKind.Explicit, Size = 16 + 8 * 6)]
    public struct DownloadClient
    {
        [FieldOffset(0)] public int Version;
        [FieldOffset(8)] public IntPtr Info;
        [FieldOffset(16 + 8 * 2)] public Destination Destination;
        [FieldOffset(16 + 8 * 3)] public Wrote Wrote;
        [FieldOffset(16 + 8 * 4)] public DownloadDone Finished;
        [FieldOffset(16 + 8 * 5)] public DownloadFailed Failed;
    }

    static byte[] Utf8(string s) { return Encoding.UTF8.GetBytes(s + "\0"); }
    public static IntPtr NewString(string s) { return WKStringCreateWithUTF8CString(Utf8(s)); }
    public static IntPtr NewUrl(string s) { return WKURLCreateWithUTF8CString(Utf8(s)); }
    public static string Read(IntPtr s)
    {
        if (s == IntPtr.Zero) return "";
        var buffer = new byte[(int)WKStringGetMaximumUTF8CStringSize(s)];
        int n = (int)WKStringGetUTF8CString(s, buffer, (UIntPtr)buffer.Length);
        return n < 2 ? "" : Encoding.UTF8.GetString(buffer, 0, n - 1);
    }
    public static string Take(IntPtr s) { var r = Read(s); if (s != IntPtr.Zero) WKRelease(s); return r; }
    public static string TakeUrl(IntPtr url)
    {
        if (url == IntPtr.Zero) return "";
        var r = Take(WKURLCopyString(url)); WKRelease(url); return r;
    }
    // Calls f with a temporary WebKit string and frees it.
    public static char[] Characters(IntPtr s) // null for anything but a string
    {
        if (s == IntPtr.Zero || WKGetTypeID(s) != WKStringGetTypeID()) return null;
        var text = new char[(int)WKStringGetLength(s)];
        WKStringGetCharacters(s, text, (UIntPtr)text.Length);
        return text;
    }
    public static void With(string s, Action<IntPtr> f) { var p = NewString(s); try { f(p); } finally { WKRelease(p); } }
}

// One tab's page, whichever engine shows it: WebView (WebKit) or EdgeView (streaming sites).
interface IPage : IDisposable
{
    UIElement Element { get; }
    string Title { get; }
    string Url { get; }
    double Progress { get; }
    bool Loading { get; }
    bool CanGoBack { get; }
    bool CanGoForward { get; }
    void Back();
    void Forward();
    void Reload();
    void Stop();
    void Load(string url);
    void Zoom(double factor);
    void ApplyZoom();
    bool Paused { get; }
    void Pause(bool on); // the page's animations
    string Blocked { get; set; } // address of a pop-up window that was not opened, or null
    void TakeFocus();
}

// What the window supplies to its tabs.
interface IBrowser
{
    WebView OpenTab(IntPtr configuration);
    void OpenLink(string url, bool front = true);
    bool Divert(WebView tab, string url);
    void CloseTab(IPage tab);
    void TabChanged(IPage tab);
    void Fullscreen(bool on);
    void Found(WebView tab, int count);
    NetworkCredential Login(WebView tab, string host, string realm, bool encrypted, bool wrong);
    void Alert(IPage tab, string host, string text);
    bool Confirm(WebView tab, string host, string text);
    string Prompt(WebView tab, string host, string text, string initial);
    string[] PickFiles(bool multiple);
    void Loaded(WebView tab);
    void Block(IPage tab, string url);
    void AllowDownload(IPage tab, string host, Action<bool> answer);
    void Reopen(IPage tab, string url);
    void OnlyDownloaded(WebView tab);
}

sealed class WebView : HwndHost, IPage
{
    // Sites pick their Safari version from this; it is the string Playwright's WebKit 27.2 sends.
    public const string SafariVersion = "27.2";
    const string UserAgent = "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/" + SafariVersion + " Safari/605.1.15";
    static readonly Dictionary<IntPtr, WebView> live = new Dictionary<IntPtr, WebView>();
    static readonly Dictionary<IntPtr, Download> downloads = new Dictionary<IntPtr, Download>(); // null until its file is known
    static IntPtr sharedConfiguration, preferences, controller, store;
    static readonly Dictionary<IntPtr, Action<string>> scripts = new Dictionary<IntPtr, Action<string>>();
    static int lastId, lastScript;
    public static readonly string Profile = Path.GetFullPath(Environment.GetEnvironmentVariable("OPENSAFARI_PROFILE") ?? Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"..\..\profile"));

    // What the tab shows: the site itself, or a page this app made in its place.
    public enum Content { Site, Start, Error, Reader }
    public Content Shows { get; private set; }
    public Content Next { get; private set; } // what the page that is loading will be; it counts once the page replaces the old one

    readonly IBrowser browser;
    readonly IntPtr id, view, page;

    public WebView(IBrowser browser, IntPtr ownerWindow, IntPtr configuration)
    {
        this.browser = browser;
        id = (IntPtr)(++lastId);
        view = WK.WKViewCreate(new WK.Rect(), configuration == IntPtr.Zero ? Configuration() : configuration, ownerWindow);
        page = WK.WKViewGetPage(view);
        live[id] = this;
        WK.WKViewSetIsInWindow(view, true);
        state.Info = navigation.Info = ui.Info = find.Info = id;
        WK.WKPageSetPageStateClient(page, ref state);
        WK.WKPageSetPageNavigationClient(page, ref navigation);
        WK.WKPageSetPageUIClient(page, ref ui);
        WK.WKPageSetPageFindClient(page, ref find);
        WK.With(UserAgent, s => WK.WKPageSetCustomUserAgent(page, s));
    }

    // One engine context and one profile for every tab, so logins are shared.
    static IntPtr Configuration()
    {
        if (sharedConfiguration != IntPtr.Zero) return sharedConfiguration;
        var folders = WK.WKWebsiteDataStoreConfigurationCreate();
        Action<string, Action<IntPtr, IntPtr>> set = (name, f) => WK.With(Path.Combine(Profile, name), p => f(folders, p));
        Directory.CreateDirectory(Profile);
        set("storage", WK.WKWebsiteDataStoreConfigurationSetGeneralStorageDirectory);
        set("cache", WK.WKWebsiteDataStoreConfigurationSetNetworkCacheDirectory);
        set("cookies.db", WK.WKWebsiteDataStoreConfigurationSetCookieStorageFile);
        set("localstorage", WK.WKWebsiteDataStoreConfigurationSetLocalStorageDirectory);
        set("indexeddb", WK.WKWebsiteDataStoreConfigurationSetIndexedDBDatabaseDirectory);
        set("websql", WK.WKWebsiteDataStoreConfigurationSetWebSQLDatabaseDirectory);
        set("cachestorage", WK.WKWebsiteDataStoreConfigurationSetCacheStorageDirectory);
        set("serviceworkers", WK.WKWebsiteDataStoreConfigurationSetServiceWorkerRegistrationDirectory);
        set("statistics", WK.WKWebsiteDataStoreConfigurationSetResourceLoadStatisticsDirectory);
        set("mediakeys", WK.WKWebsiteDataStoreConfigurationSetMediaKeysStorageDirectory);
        store = WK.WKWebsiteDataStoreCreateWithConfiguration(folders);
        WK.WKWebsiteDataStoreEnableDefaultNetworkProxySettings(store); // none
        UseProxy();
        sharedConfiguration = WK.WKPageConfigurationCreate();
        var context = WK.WKContextCreateWithConfiguration(WK.WKContextConfigurationCreate());
        WK.WKContextSetClient(context, ref engine);
        WK.WKContextSetPrewarmsProcessesAutomatically(context, true); // one process waits for the next tab or website, 35 MB for 0.1 to 0.4 seconds
        WK.WKPageConfigurationSetContext(sharedConfiguration, context);
        WK.WKPageConfigurationSetWebsiteDataStore(sharedConfiguration, store);
        controller = WK.WKUserContentControllerCreate();
        WK.WKPageConfigurationSetUserContentController(sharedConfiguration, controller);
        Streams.Start(context, controller);
        preferences = WK.WKPageConfigurationGetPreferences(sharedConfiguration);
        Apply();
        return sharedConfiguration;
    }

    // WebKit does not look at the proxy set in Windows. Without one set by hand, finding it can take Windows seconds.
    // shortcut: one proxy for all websites, looked up at start, exceptions by name only; a script that chooses per website needs more.
    static async void UseProxy()
    {
        const string Key = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Internet Settings";
        var anywhere = new Uri("https://www.example.com/");
        var find = Task.Run(() => { try { return WebRequest.GetSystemWebProxy().GetProxy(anywhere); } catch (FormatException) { return null; } }); // a setting that .NET cannot read
        if (Equals(Microsoft.Win32.Registry.GetValue(Key, "ProxyEnable", 0), 1) || Microsoft.Win32.Registry.GetValue(Key, "AutoConfigURL", null) != null) find.Wait(3000);
        var proxy = await find;
        if (proxy == null || proxy == anywhere) return;
        var except = "localhost;127.0.0.1;" + Microsoft.Win32.Registry.GetValue(Key, "ProxyOverride", "");
        var url = WK.NewUrl(proxy.AbsoluteUri);
        WK.With(string.Join(",", except.Split(';').Select(x => Range(x.Trim()).TrimStart('*')).Where(x => x != "" && x[0] != '<')), names => WK.WKWebsiteDataStoreEnableCustomNetworkProxySettings(store, url, names));
        WK.WKRelease(url);
    }

    // Windows writes "192.168.*", WebKit's network part understands "192.168.0.0/16".
    static string Range(string x)
    {
        byte b;
        var parts = x.Split('.').TakeWhile(p => p != "*").ToArray();
        return !x.EndsWith("*") || parts.Length == 0 || parts.Length > 3 || !parts.All(p => byte.TryParse(p, out b)) ? x
            : string.Join(".", parts.Concat(Enumerable.Repeat("0", 4 - parts.Length))) + "/" + 8 * parts.Length;
    }

    // The names under which websites ask for the system's own font. WebKit on Windows knows none of them and took Times New Roman.
    const string Fonts = @"for(const n of ['system-ui','-apple-system','BlinkMacSystemFont','ui-sans-serif'])for(const style of ['normal','italic'])document.fonts.add(new FontFace(n,'local(""Segoe UI"")',{weight:'100 900',style}))";

    // Hands the settings to WebKit. Preferences reach open pages, scripts the pages opened from now on.
    public static void Apply()
    {
        const uint Never = 1, NoNewFromEmbedded = 2, NoneFromEmbedded = 3;
        if (preferences == IntPtr.Zero) return;
        bool block = Settings.On("cookies.block"), tracking = Settings.On("tracking");
        WK.WKPreferencesSetJavaScriptMarkupEnabled(preferences, Settings.On("javascript")); // the other switch would stop this app's own scripts too
        WK.WKPreferencesSetMediaCapabilitiesEnabled(preferences, false); // says that nothing can be streamed, also to workers; Stream.js answers instead
        WK.WKPreferencesSetMinimumFontSize(preferences, (uint)Settings.Number("font"));
        WK.WKPreferencesSetTabsToLinks(preferences, Settings.On("tab.links"));
        WK.With(Settings.Get("encoding"), name => WK.WKPreferencesSetDefaultTextEncodingName(preferences, name));
        WK.WKPreferencesSetDeveloperExtrasEnabled(preferences, Settings.On("developer"));
        WK.WKPreferencesSetHiddenPageCSSAnimationSuspensionEnabled(preferences, true); // both as on a Mac
        WK.WKPreferencesSetHiddenPageDOMTimerThrottlingEnabled(preferences, true);
        WK.WKPreferencesSetStorageBlockingPolicy(preferences, block ? 2u : tracking ? 1u : 0u); // 1 = embedded sites, 2 = all
        WK.WKWebsiteDataStoreSetResourceLoadStatisticsEnabled(store, tracking);
        WK.WKHTTPCookieStoreSetHTTPCookieAcceptPolicy(WK.WKWebsiteDataStoreGetHTTPCookieStore(store), block ? Never : tracking ? NoneFromEmbedded : NoNewFromEmbedded, IntPtr.Zero, nothing); // the last is this engine's default
        foreach (var f in Features())
        {
            var own = Settings.Get("flag." + f.Key);
            if (own == "" && !switched.Contains(f.Key)) continue; // this engine starts some of them differently from the listed default
            switched.Add(f.Key);
            WK.With(f.Key, key => WK.WKPreferencesSetExperimentalFeatureForKey(preferences, own == "" ? f.Default : own == "1", key));
        }

        WK.WKUserContentControllerRemoveAllUserScripts(controller);
        Extensions.Add(controller, Pages.MotionScript, true, false);
        Extensions.Add(controller, Fonts, true, false);
        if (Settings.On("javascript")) Extensions.Add(controller, Streams.Script, true, false);
        var css = Settings.Get("css");
        try
        {
            if (File.Exists(css))
                Extensions.Add(controller, "(function(){var s=new CSSStyleSheet();s.replaceSync(" + System.Web.HttpUtility.JavaScriptStringEncode(File.ReadAllText(css), true) + ");document.adoptedStyleSheets=document.adoptedStyleSheets.concat(s)})()", true, false);
        }
        catch (IOException) { } // another program holds the file: better without the style than no browser
        catch (UnauthorizedAccessException) { }
        Extensions.Load(controller);
    }

    public sealed class Feature { public string Key, Name, Details; public bool Default; }
    static List<Feature> features;
    static readonly HashSet<string> switched = new HashSet<string>();

    // WebKit's own list of parts that can be switched.
    public static List<Feature> Features()
    {
        if (features != null) return features;
        if (preferences == IntPtr.Zero) Configuration(); // comes back here
        if (features != null) return features;
        var all = WK.WKPreferencesCopyExperimentalFeatures(preferences);
        features = new List<Feature>();
        for (uint i = 0; i < (uint)WK.WKArrayGetSize(all); i++)
        {
            var f = WK.WKArrayGetItemAtIndex(all, (UIntPtr)i);
            if (!WK.WKFeatureIsHidden(f)) features.Add(new Feature { Key = WK.Take(WK.WKFeatureCopyKey(f)), Name = WK.Take(WK.WKFeatureCopyName(f)), Details = WK.Take(WK.WKFeatureCopyDetails(f)), Default = WK.WKFeatureDefaultValue(f) });
        }
        WK.WKRelease(all);
        features.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
        return features;
    }

    static readonly WK.Done nothing = context => { };
    static TaskCompletionSource<bool> removed;
    static int removing;
    static readonly WK.Done removedOne = context => { if (--removing > 0) return; Apply(); removed.SetResult(true); };

    // Cookies, caches and everything else that websites stored.
    public static Task RemoveData()
    {
        if (removing > 0) return removed.Task;
        Configuration();
        removed = new TaskCompletionSource<bool>();
        removing = 5;
        var cookies = WK.WKWebsiteDataStoreGetHTTPCookieStore(store);
        WK.WKHTTPCookieStoreSetHTTPCookieAcceptPolicy(cookies, 2, IntPtr.Zero, nothing); // while cookies are blocked WebKit does not delete them either; Apply puts it back
        WK.WKHTTPCookieStoreDeleteAllCookies(cookies, IntPtr.Zero, removedOne);
        WK.WKWebsiteDataStoreStatisticsClearThroughWebsiteDataRemoval(store, IntPtr.Zero, removedOne);
        WK.WKWebsiteDataStoreClearStorage(store, IntPtr.Zero, removedOne);
        WK.WKWebsiteDataStoreRemoveNetworkCache(store, IntPtr.Zero, removedOne);
        WK.WKWebsiteDataStoreRemoveMemoryCaches(store, IntPtr.Zero, removedOne);
        return removed.Task;
    }

    protected override HandleRef BuildWindowCore(HandleRef parent) { return new HandleRef(this, Window); }
    protected override void DestroyWindowCore(HandleRef window)
    {
        live.Remove(id);
        // Order matters: WebKit closes the page when its window is destroyed, and the window still points at the view.
        DestroyWindow(window.Handle);
        WK.WKRelease(view);
    }

    // Windows can lose part of the page's picture, such as what was off the screen, and WebKit does not notice: ask it to draw again.
    int asked; // repaints asked for since the last one began
    public int Repaints { get; private set; }
    static readonly WK.Repainted repainted = (error, tab) =>
    {
        WebView v;
        if (!live.TryGetValue(tab, out v)) return;
        bool again = v.asked > 1;
        v.asked = 0;
        v.Repaints++;
        if (again) v.Repaint();
    };
    public void Repaint() { if (asked++ == 0) WK.WKPageForceRepaint(page, id, repainted); }

    protected override bool TabIntoCore(System.Windows.Input.TraversalRequest request) { SetFocus(Window); return true; }

    DateTime menuClick; // "Open Link in New Window" does not count as a click of the user for WebKit

    // The page covers the window's resize border, so let the outer few pixels fall through to the window.
    protected override IntPtr WndProc(IntPtr hwnd, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        const int Size = 5, NcHitTest = 0x84, Transparent = -1, Wheel = 0x20A, SidewaysWheel = 0x20E, Control = 8, LeftUp = 0x202, MiddleUp = 0x208, MenuCommand = 0x126, KeyDown = 0x100, Enter = 0x0D, Shift = 4, LinesPerNotch = 0x68, CharsPerNotch = 0x6C;
        WK.Rect r;
        // This WebKit build draws at the screen's scale but takes the size it is sent as unscaled, so send it scaled down.
        if (message == Size)
        {
            int dpi = GetDpiForWindow(hwnd), width = (int)((long)l & 0xffff) * 96 / dpi, height = (int)(((long)l >> 16) & 0xffff) * 96 / dpi;
            handled = true;
            return CallWindowProc(GetClassLongPtr(hwnd, ClassProc), hwnd, message, w, (IntPtr)(height << 16 | width));
        }
        if (message == NcHitTest && GetWindowRect(GetAncestor(hwnd, 2), out r))
        {
            int x = (short)((long)l & 0xffff), y = (short)(((long)l >> 16) & 0xffff), edge = 6 * GetDpiForWindow(hwnd) / 96;
            if (x < r.Left + edge || x >= r.Right - edge || y >= r.Bottom - edge) { handled = true; return (IntPtr)Transparent; }
        }
        if (message == MenuCommand) menuClick = DateTime.UtcNow;
        if (message == KeyDown && (int)w == Enter) newTabClick = DateTime.MinValue;
        if (message == MiddleUp || message == LeftUp) newTabClick = message == MiddleUp || ((long)w & Control) != 0 ? DateTime.UtcNow : DateTime.MinValue;
        if (message == Wheel || message == SidewaysWheel)
        {
            int delta = (short)((long)w >> 16), keys = (int)((long)w & 0xffff), lines = 0;
            SystemParametersInfo(message == SidewaysWheel || (keys & Shift) != 0 ? CharsPerNotch : LinesPerNotch, 0, ref lines, 0);
            // Ctrl + wheel is not a scroll. With "one screen at a time" set in Windows, lines is -1 and every message scrolls a whole screen.
            if ((keys & Control) == 0 && lines > 0)
            {
                if (message != wheel || Math.Sign(delta) != Math.Sign(owed)) owed = 0;
                pixels = lines * 100 / 360.0; owed += delta * pixels; wheel = message; wheelKeys = keys; wheelAt = l;
                if (Math.Abs(delta) < 120) Scroll((int)owed); // touchpads already send small steps
                else if (!gliding) { sinceStep.Restart(); NextFrame(); }
                handled = true;
                return IntPtr.Zero;
            }
        }
        if (message == Frame) { Glide(); handled = true; return IntPtr.Zero; }
        return base.WndProc(hwnd, message, w, l, ref handled);
    }

    // WebKit on Windows jumps 100 pixels per wheel notch, so hand it each notch in small steps, one per frame of the screen, slowing
    // towards the end. WPF's own frame event came only every 31 ms on a 120 Hz screen.
    double owed, pixels; // still to scroll, in pixels; what WebKit makes of one unit of the wheel (a notch is 120)
    int wheel, wheelKeys;
    IntPtr wheelAt;
    bool gliding;
    readonly Stopwatch sinceStep = new Stopwatch();
    const int Frame = 0x8053; // a message of our own
    void NextFrame()
    {
        gliding = true;
        var window = Window;
        ThreadPool.QueueUserWorkItem(delegate { if (DwmFlush() != 0) Thread.Sleep(8); PostMessage(window, Frame, IntPtr.Zero, IntPtr.Zero); });
    }

    void Glide()
    {
        int way = Math.Sign(owed), distance = (int)Math.Round(owed * (1 - Math.Exp(-sinceStep.Elapsed.TotalMilliseconds / 45)));
        sinceStep.Restart();
        Scroll(distance != 0 ? distance : way);
        if (Math.Abs(owed) >= 1 && Math.Sign(owed) == way) { NextFrame(); return; }
        owed = 0;
        gliding = false;
    }

    // WebKit drops fractions of a pixel at each step, so send what gives whole pixels, and count what it makes of that.
    // shortcut: sideways wheels round the other way and can end a few pixels off.
    void Scroll(int distance)
    {
        if (distance == 0) return;
        int step = (int)Math.Floor(distance / pixels - 0.01);
        if (step == 0) step = 1;
        owed -= Math.Ceiling(step * pixels - 1e-6);
        CallWindowProc(GetClassLongPtr(Window, ClassProc), Window, wheel, (IntPtr)((long)step << 16 | (uint)wheelKeys), wheelAt);
    }
    const int ClassProc = -24;
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr SetFocus(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);
    [DllImport("user32.dll")] static extern int GetDpiForWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetClassLongPtr(IntPtr h, int index);
    [DllImport("dwmapi.dll")] static extern int DwmFlush(); // waits for the next frame of the screen
    [DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool SystemParametersInfo(int what, int size, ref int value, int flags);
    [DllImport("user32.dll")] static extern IntPtr CallWindowProc(IntPtr proc, IntPtr h, int m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out WK.Rect r);

    public IntPtr Window { get { return WK.WKViewGetWindow(view); } }
    string later; // a tab from last time opens its address when it is first looked at
    public void LoadLater(string url) { later = url; }
    public void LoadNow() { if (later != null) Load(later); }

    public string Title { get { return later != null ? "" : WK.Take(WK.WKPageCopyTitle(page)); } }
    public string Url { get { return later ?? WK.TakeUrl(WK.WKPageCopyActiveURL(page)); } }
    public double Progress { get { return WK.WKPageGetEstimatedProgress(page); } }
    public bool Loading { get { var p = Progress; return later != null || p > 0 && p < 1; } }
    public bool CanGoBack { get { return WK.WKPageCanGoBack(page); } }
    public bool CanGoForward { get { return WK.WKPageCanGoForward(page); } }
    public void Back() { WK.WKPageGoBack(page); }
    public void Forward() { WK.WKPageGoForward(page); }
    public void Reload() { WK.WKPageReload(page); }
    public void Stop() { typed = false; went++; WK.WKPageStopLoading(page); }
    public void Load(string url) { later = null; typed = true; var u = WK.NewUrl(url); WK.WKPageLoadURL(page, u); WK.WKRelease(u); }
    public void LoadHtml(string html, Content shows) { Next = shows; WK.With(html, h => WK.WKPageLoadHTMLString(page, h, IntPtr.Zero)); }
    public UIElement Element { get { return this; } }
    public void TakeFocus() { SetFocus(Window); }

    // done gets the script's result if it is a string, otherwise null. The page takes the script for a click of the user, unless it is
    // automatic: then it cannot start sound or open windows. An automatic script must be a single expression.
    public void Run(string script, Action<string> done = null, bool automatic = false)
    {
        var key = IntPtr.Zero;
        if (done != null) scripts[key = (IntPtr)(++lastScript)] = r => { if (live.ContainsKey(id)) done(r); }; // the answer can come after the tab was closed
        if (automatic) WK.With("return " + script, s => WK.WKPageCallAsyncJavaScriptWithoutUserGesture(page, s, IntPtr.Zero, IntPtr.Zero, key, scriptDone));
        else WK.With(script, s => WK.WKPageEvaluateJavaScriptInMainFrame(page, s, key, scriptDone));
    }

    public void Find(string text, bool backwards)
    {
        const uint IgnoreCase = 1, Backwards = 8, Wrap = 16, Overlay = 32, Highlight = 128;
        WK.With(text, s => WK.WKPageFindString(page, s, IgnoreCase | Wrap | Overlay | Highlight | (backwards ? Backwards : 0), 1000));
    }
    public void EndFind() { WK.WKPageHideFindUI(page); }

    // Shows our own HTML in place of a site's page; the address stays the site's.
    public void Replace(string url, string html, Content shows)
    {
        Next = shows;
        var u = WK.NewUrl(url);
        WK.With(html, h => WK.WKPageLoadAlternateHTMLString(page, h, u, u));
        WK.WKRelease(u);
    }

    DateTime newTabClick; // the last click that asks for a new tab: with Ctrl or the middle button
    bool typed, saveNext; // an address from the user or this app rather than a link; the next page is a file to save
    public string Warned; // the address that this tab last warned about
    public string Blocked { get; set; }
    public bool Paused { get; private set; }
    public string LeftReader; // the page the user left Reader on, so that it does not open by itself again
    public bool Empty { get { var url = WK.TakeUrl(WK.WKPageCopyCommittedURL(page)); return Shows == Content.Site && (url == "" || url == "about:blank"); } }
    string Host { get { return Shows == Content.Start || Url == "" || Url == "about:blank" ? "" : Pages.Host(Url); } }

    public void Zoom(double factor)
    {
        double now = WK.WKPageGetPageZoomFactor(page);
        if (Host == "") WK.WKPageSetPageZoomFactor(page, factor == 0 ? 1 : Math.Max(0.3, Math.Min(5, now * factor)));
        else Settings.Zoom(Host, now, factor); // comes back through ApplyZoom
    }
    public void ApplyZoom()
    {
        double zoom = Settings.ZoomOf(Host);
        if (Math.Abs(WK.WKPageGetPageZoomFactor(page) - zoom) > 0.001) WK.WKPageSetPageZoomFactor(page, zoom);
    }

    public void Pause(bool on)
    {
        Paused = on;
        Run(Pages.MotionMessage(on), null, true);
    }
    public void Inspect() { WK.WKInspectorShow(WK.WKPageGetInspector(page)); }
    public void Save(string url) { saveNext = true; Load(url); }

    // Callbacks are static: WebKit keeps raw pointers to them, so they must never be collected.
    static WK.StateClient state;
    static WK.NavigationClient navigation;
    static WK.UIClient ui;
    static WK.DownloadClient download;
    static WK.FindClient find;
    static WK.ContextClient engine;
    static readonly WK.ScriptDone scriptDone = (result, error, key) =>
    {
        Action<string> done;
        if (!scripts.TryGetValue(key, out done)) return;
        scripts.Remove(key);
        done(result != IntPtr.Zero && WK.WKGetTypeID(result) == WK.WKStringGetTypeID() ? WK.Read(result) : null);
    };

    static WebView()
    {
        WK.Changed changed = tab => With(tab, t => t.browser.TabChanged(t));
        state = new WK.StateClient { Loading = changed, Title = changed, Url = changed, Progress = changed, Back = changed, Forward = changed };
        navigation = new WK.NavigationClient
        {
            Version = 3,
            Action = (p, action, listener, u, tab) =>
            {
                const uint LinkClicked = 0;
                WebView t;
                var frame = WK.WKNavigationActionCopyTargetFrameInfo(action);
                bool main = frame != IntPtr.Zero && WK.WKFrameInfoGetIsMainFrame(frame);
                bool save = WK.WKNavigationActionShouldPerformDownload(action);
                if (save) MaySave(listener, tab, frame, IntPtr.Zero);
                if (frame != IntPtr.Zero) WK.WKRelease(frame);
                if (save) return;
                if (!live.TryGetValue(tab, out t)) { WK.WKFramePolicyListenerUse(listener); return; }
                var url = UrlOf(WK.WKNavigationActionCopyRequest(action));
                if (WK.WKNavigationActionGetNavigationType(action) == LinkClicked && DateTime.UtcNow - t.newTabClick < TimeSpan.FromSeconds(10) && Settings.On("tab.click") && Pages.IsSite(url))
                {
                    t.newTabClick = DateTime.MinValue;
                    WK.WKFramePolicyListenerIgnore(listener);
                    t.Dispatcher.BeginInvoke(new Action(() => t.browser.OpenLink(url, Settings.On("tab.front"))));
                    return;
                }
                if (!main) { WK.WKFramePolicyListenerUse(listener); return; }
                t.went++;
                if (t.saveNext) { t.saveNext = false; WK.WKFramePolicyListenerDownload(listener); return; }
                if (t.browser.Divert(t, url)) { t.typed = false; WK.WKFramePolicyListenerIgnore(listener); return; }
                if (url != "about:blank") t.Next = Content.Site; // the start page is announced as about:blank, our other pages not at all
                var policies = WK.WKWebsitePoliciesCreate();
                int autoplay;
                WK.WKWebsitePoliciesSetAutoplayPolicy(policies, int.TryParse(Settings.Site("autoplay", Pages.Host(url)), out autoplay) ? autoplay : 2);
                WK.WKFramePolicyListenerUseWithPolicies(listener, policies);
                WK.WKRelease(policies);
            },
            Challenge = (p, challenge, tab) => SignIn(challenge, tab),
            Response = (p, response, listener, u, tab) =>
            {
                var r = WK.WKNavigationResponseCopyResponse(response);
                bool save = WK.WKURLResponseIsAttachment(r) || !WK.WKNavigationResponseCanShowMIMEType(response) && WK.Take(WK.WKURLResponseCopyMIMEType(r)) != "";
                if (save)
                {
                    var frame = WK.WKNavigationResponseCopyFrameInfo(response);
                    MaySave(listener, tab, frame, r);
                    if (frame != IntPtr.Zero) WK.WKRelease(frame);
                }
                else WK.WKFramePolicyListenerUse(listener);
                WK.WKRelease(r);
            },
            Committed = (p, n, u, tab) => With(tab, t => { t.Shows = t.Next; t.typed = t.Paused = false; t.Blocked = null; t.ApplyZoom(); t.browser.TabChanged(t); }),
            Finished = (p, n, u, tab) => With(tab, t => t.browser.Loaded(t)),
            FailedProvisional = (p, n, error, u, tab) => With(tab, t => t.ShowError(error)),
            ActionDownload = (p, s, d, tab) => Track(d, tab),
            ResponseDownload = (p, s, d, tab) => Track(d, tab),
            MenuDownload = (p, d, tab) => Track(d, tab)
        };
        engine = new WK.ContextClient { NetworkCrashed = (context, info) => Application.Current.Dispatcher.BeginInvoke(new Action(Apply)) }; // its successor does not know the cookie settings
        find = new WK.FindClient
        {
            Found = (p, text, count, tab) => With(tab, t => t.browser.Found(t, (int)count)),
            NotFound = (p, text, tab) => With(tab, t => t.browser.Found(t, 0))
        };
        ui = new WK.UIClient
        {
            Version = 6,
            Close = (p, tab) => With(tab, t => t.Dispatcher.BeginInvoke(new Action(() => t.browser.CloseTab(t)))),
            CreatePage = (p, configuration, a, f, tab) =>
            {
                WebView opener;
                if (!live.TryGetValue(tab, out opener)) return IntPtr.Zero;
                var policy = Settings.Site("popups", opener.Host);
                if (policy != "allow" && !WK.WKNavigationActionHasUnconsumedUserGesture(a) && DateTime.UtcNow - opener.menuClick > TimeSpan.FromSeconds(2))
                {
                    var url = UrlOf(WK.WKNavigationActionCopyRequest(a));
                    if (policy == "notify") opener.browser.Block(opener, url);
                    return IntPtr.Zero;
                }
                return WK.WKRetain(opener.browser.OpenTab(configuration).page);
            },
            Alert = (p, m, f, origin, l, tab) => Ask(tab, l, m, origin, (t, host, text) =>
            {
                t.browser.Alert(t, host, text);
                WK.WKPageRunJavaScriptAlertResultListenerCall(l);
            }),
            Confirm = (p, m, f, origin, l, tab) => Ask(tab, l, m, origin, (t, host, text) =>
                WK.WKPageRunJavaScriptConfirmResultListenerCall(l, t.browser.Confirm(t, host, text))),
            Prompt = (p, m, initial, f, origin, l, tab) =>
            {
                var start = WK.Read(initial);
                Ask(tab, l, m, origin, (t, host, text) =>
                {
                    var answer = t.browser.Prompt(t, host, text, start);
                    if (answer == null) WK.WKPageRunJavaScriptPromptResultListenerCall(l, IntPtr.Zero);
                    else WK.With(answer, x => WK.WKPageRunJavaScriptPromptResultListenerCall(l, x));
                });
            },
            OpenPanel = (p, f, parameters, l, tab) =>
            {
                bool multiple = WK.WKOpenPanelParametersGetAllowsMultipleFiles(parameters);
                Ask(tab, l, IntPtr.Zero, IntPtr.Zero, (t, host, text) =>
                {
                    var files = t.browser.PickFiles(multiple);
                    if (files == null) { WK.WKOpenPanelResultListenerCancel(l); return; }
                    var urls = Array.ConvertAll(files, x => WK.NewUrl(new Uri(x).AbsoluteUri));
                    var list = WK.WKArrayCreate(urls, (UIntPtr)urls.Length);
                    var anyType = WK.WKArrayCreate(new IntPtr[0], UIntPtr.Zero); // WebKit crashes on a null list here
                    WK.WKOpenPanelResultListenerChooseFiles(l, list, anyType);
                    WK.WKRelease(anyType);
                    WK.WKRelease(list);
                    Array.ForEach(urls, WK.WKRelease);
                });
            }
        };
        download = new WK.DownloadClient
        {
            Destination = (d, r, suggested, tab) =>
            {
                // No path means no download, and then WebKit does not call back again.
                string name = WK.Read(suggested), url = UrlOf(WK.WKDownloadCopyRequest(d));
                int status = WK.WKURLResponseHTTPStatusCode(r);
                Download row;
                try
                {
                    if (status >= 400) throw new IOException("The website answered with error " + status + ".");
                    var path = Downloads.Reserve(name);
                    row = new Download { Url = url, Target = path, Partial = path + ".download", Total = WK.WKURLResponseGetExpectedContentLength(r) };
                }
                catch (Exception e)
                {
                    if (!(e is IOException) && !(e is UnauthorizedAccessException)) throw;
                    downloads.Remove(d);
                    Application.Current.Dispatcher.BeginInvoke(new Action(() => { WK.WKRelease(d); Downloads.Fail(name, url, e.Message); }));
                    return IntPtr.Zero;
                }
                downloads[d] = row;
                row.Stop = row.Forget = () => { Download mine; if (downloads.TryGetValue(d, out mine) && mine == row) WK.WKDownloadCancel(d, d, cancelled); };
                Downloads.Start(row);
                if (Settings.On("download.ask")) Place(row);
                return WK.NewString(row.Partial);
            },
            Wrote = (d, bytes, total, expected, tab) => { Download row; if (downloads.TryGetValue(d, out row) && row != null) row.Received += bytes; }, // the other two numbers are 0 on Windows
            Finished = (d, tab) => EndDownload(d, Download.Is.Finished, ""),
            Failed = (d, error, r, tab) => EndDownload(d, Download.Is.Failed, WK.Take(WK.WKErrorCopyLocalizedDescription(error)))
        };
    }

    static string UrlOf(IntPtr request)
    {
        if (request == IntPtr.Zero) return "";
        var url = WK.TakeUrl(WK.WKURLRequestCopyURL(request));
        WK.WKRelease(request);
        return url;
    }

    // The website that counts is the one on screen; for an embedded page that page's own, and for an address the user
    // typed the one that answers. response is 0 for a link with the download attribute.
    static void MaySave(IntPtr listener, IntPtr tab, IntPtr frame, IntPtr response)
    {
        WebView t;
        if (!live.TryGetValue(tab, out t)) { WK.WKFramePolicyListenerIgnore(listener); return; }
        var url = WK.TakeUrl(WK.WKPageCopyCommittedURL(t.page));
        if (frame != IntPtr.Zero && !WK.WKFrameInfoGetIsMainFrame(frame))
        {
            var origin = WK.WKFrameInfoCopySecurityOrigin(frame);
            if (origin != IntPtr.Zero)
            {
                int port = WK.WKSecurityOriginGetPort(origin);
                var own = WK.Take(WK.WKSecurityOriginCopyProtocol(origin)) + "://" + WK.Take(WK.WKSecurityOriginCopyHost(origin)) + (port == 0 ? "" : ":" + port);
                url = own; // nothing useful for a page without an origin: then the question names no website and is not remembered
                WK.WKRelease(origin);
            }
        }
        else if (response != IntPtr.Zero && (t.typed || !Pages.IsSite(url))) url = WK.TakeUrl(WK.WKURLResponseCopyURL(response));
        WK.WKRetain(listener);
        t.browser.AllowDownload(t, Pages.IsSite(url) ? Pages.Host(url) : "", yes =>
        {
            if (yes && live.ContainsKey(tab)) WK.WKFramePolicyListenerDownload(listener);
            else { WK.WKFramePolicyListenerIgnore(listener); t.typed = false; }
            WK.WKRelease(listener);
        });
    }

    // "Ask for each download": the file starts to arrive while the user chooses its place.
    static void Place(Download d)
    {
        d.Choosing = true;
        Application.Current.Dispatcher.BeginInvoke(new Action(() =>
        {
            var path = Downloads.PickFile(d.Target);
            d.Choosing = false;
            if (path != null) { d.Target = path; d.Replace = File.Exists(path); }
            if (!d.Running) return;
            if (path == null) { Downloads.Remove(d); if (d.Complete) try { File.Delete(d.Partial); } catch (IOException) { } }
            else if (d.Complete) Downloads.Complete(d);
            else d.Tell();
        }));
    }

    static void With(IntPtr tab, Action<WebView> f) { WebView t; if (live.TryGetValue(tab, out t)) f(t); }

    // Shown after the callback returns: a dialog runs its own message loop, and a tab closed from there must not still be in use by WebKit.
    static void Ask(IntPtr tab, IntPtr listener, IntPtr message, IntPtr origin, Action<WebView, string, string> show)
    {
        var text = WK.Read(message);
        var host = origin == IntPtr.Zero ? "" : WK.Take(WK.WKSecurityOriginCopyHost(origin));
        WK.WKRetain(listener);
        With(tab, t => t.Dispatcher.BeginInvoke(new Action(() => { With(tab, live => show(live, host, text)); WK.WKRelease(listener); })));
    }

    // Sites that ask for a name and password in a browser popup. Bad certificates arrive here too and are always refused.
    static void SignIn(IntPtr challenge, IntPtr tab)
    {
        const int Basic = 2, Digest = 3, Ntlm = 5, Https = 2, ForSession = 1;
        var listener = WK.WKAuthenticationChallengeGetDecisionListener(challenge);
        var space = WK.WKAuthenticationChallengeGetProtectionSpace(challenge);
        int scheme = WK.WKProtectionSpaceGetAuthenticationScheme(space);
        string host = WK.Take(WK.WKProtectionSpaceCopyHost(space)), realm = WK.Take(WK.WKProtectionSpaceCopyRealm(space));
        bool encrypted = WK.WKProtectionSpaceGetServerType(space) == Https, wrong = WK.WKAuthenticationChallengeGetPreviousFailureCount(challenge) > 0;
        WebView asked;
        Uri at;
        // Only the site in the address field may ask, so an embedded image or frame cannot fish for passwords.
        if ((scheme != Basic && scheme != Digest && scheme != Ntlm) || !live.TryGetValue(tab, out asked)
            || !Uri.TryCreate(asked.Url, UriKind.Absolute, out at) || !string.Equals(at.Host, host, StringComparison.OrdinalIgnoreCase))
        {
            WK.WKAuthenticationDecisionListenerRejectProtectionSpaceAndContinue(listener);
            return;
        }
        WK.WKRetain(listener);
        asked.Dispatcher.BeginInvoke(new Action(() =>
        {
            NetworkCredential login = null;
            With(tab, t => login = t.browser.Login(t, host, realm, encrypted, wrong));
            if (login == null) WK.WKAuthenticationDecisionListenerRejectProtectionSpaceAndContinue(listener);
            else WK.With(login.UserName, name => WK.With(login.Password, password =>
            {
                var credential = WK.WKCredentialCreate(name, password, ForSession);
                WK.WKAuthenticationDecisionListenerUseCredential(listener, credential);
                WK.WKRelease(credential);
            }));
            WK.WKRelease(listener);
        }));
    }

    static void Track(IntPtr d, IntPtr tab)
    {
        WK.WKRetain(d);
        downloads[d] = null;
        download.Info = tab;
        WK.WKDownloadSetClient(d, ref download);
        With(tab, t =>
        {
            t.typed = false;
            t.Dispatcher.BeginInvoke(new Action(() => t.browser.OnlyDownloaded(t)));
        });
    }

    static readonly WK.Cancelled cancelled = (resumeData, d) => EndDownload(d, Download.Is.Stopped, "");

    // After a cancel WebKit may report the end as well, so only the first report counts.
    static void EndDownload(IntPtr d, Download.Is state, string error)
    {
        Download row;
        if (!downloads.TryGetValue(d, out row)) return;
        downloads.Remove(d);
        if (row == null) { var url = UrlOf(WK.WKDownloadCopyRequest(d)); var path = url.Split('?')[0]; Downloads.Fail(path.Substring(path.LastIndexOf('/') + 1), url, error); }
        else if (state != Download.Is.Finished) { if (Downloads.List.Contains(row)) Downloads.End(row, state, error); }
        else if (row.Choosing) row.Complete = true;
        else Downloads.Complete(row);
        Application.Current.Dispatcher.BeginInvoke(new Action(() => WK.WKRelease(d))); // WebKit is still using it
    }

    static readonly HashSet<string> rechecked = new HashSet<string>();
    int went; // counts the pages that this tab was sent to

    // WebKit trusts only those of Windows' trusted roots that this computer has stored already. Windows stores the others when it
    // checks a certificate itself, so it does that here, by its own rules, and only if it agrees the page is loaded again, once.
    async void Recheck(string url, string reason)
    {
        int before = went;
        var trusted = await Task.Run(() =>
        {
            try
            {
                var ask = (HttpWebRequest)WebRequest.Create(new Uri(new Uri(url), "/"));
                ask.Method = "HEAD"; ask.AllowAutoRedirect = false; ask.Timeout = 10000;
                using (ask.GetResponse()) return true;
            }
            catch (WebException e) { return e.Response != null; }
            catch (Exception) { return false; } // such as a proxy setting that .NET cannot read; the page keeps its error
        });
        if (!trusted) rechecked.Remove(Pages.Host(url)); // the next visit may ask again
        if (!live.ContainsKey(id) || went != before) return; // the user went on
        if (trusted) { var byUser = typed; Load(url); typed = byUser; }
        else Replace(url, Pages.Error(url, reason), Content.Error);
    }

    void ShowError(IntPtr error)
    {
        int code = WK.WKErrorGetErrorCode(error);
        // 102 = became a download, 302 = stopped by the user: not failures to show.
        var domain = WK.Take(WK.WKErrorCopyDomain(error));
        if (domain == "WebKitErrorDomain" && (code == 102 || code == 302)) return;
        string url = WK.TakeUrl(WK.WKErrorCopyFailingURL(error)), reason = WK.Take(WK.WKErrorCopyLocalizedDescription(error));
        if (domain == "CurlErrorDomain" && code == 60 && url.StartsWith("https://") && rechecked.Add(Pages.Host(url))) { Recheck(url, reason); return; }
        Replace(url, Pages.Error(url, reason), Content.Error);
    }
}
