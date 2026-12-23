using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Xml;
using Microsoft.Win32;
using Windows.Media;
using Windows.Media.Control;
using Windows.Storage.Streams;
using Forms = System.Windows.Forms;
using Drawing = System.Drawing;
using PathIO = System.IO.Path;

[assembly: AssemblyTitle("Echo Widget")]
[assembly: AssemblyDescription("Modern Windows Desktop Music Widget")]
[assembly: AssemblyProduct("Echo Widget")]
[assembly: AssemblyVersion("1.0.0.0")]
[assembly: AssemblyFileVersion("1.0.0.0")]

namespace EchoWidgetApp
{
    [DataContract]
    internal class ConfigData
    {
        [DataMember] public double Left = 100;
        [DataMember] public double Top = 100;
        [DataMember] public bool Topmost = true;
        [DataMember] public string Lang = "ru";
        [DataMember] public int Delay = 0;
        [DataMember] public string Theme = "mono";
        [DataMember] public bool AutoHide = false;
        [DataMember] public string BookmarkColor = "white";
        [DataMember] public string HideAnim = "float";
        [DataMember] public bool DesktopShortcutCreated = false;
        [DataMember] public bool BwArt = false;
        [DataMember] public bool LockPos = false;
    }

    [DataContract]
    internal class LikeItem
    {
        [DataMember] public string Key = "";
        [DataMember] public string Title = "";
        [DataMember] public string Artist = "";
        [DataMember] public string App = "";
        [DataMember] public string LikedAt = "";
    }

    [DataContract]
    internal class HistoryItem
    {
        [DataMember] public string Id = "";
        [DataMember] public string Key = "";
        [DataMember] public string Title = "";
        [DataMember] public string Artist = "";
        [DataMember] public string App = "";
        [DataMember] public string PlayedAt = "";
    }

    internal sealed class ThemeSpec
    {
        public string Id, NameRu, NameEn;
        public int Corner;
        public string ShadowColor;
        public double ShadowOpacity;
        public Dictionary<string, string> Colors = new Dictionary<string, string>();
    }

    internal sealed class BookmarkSpec
    {
        public string Id, NameRu, NameEn, Bg, Fg, Border;
    }

    internal sealed class AnimSpec
    {
        public string Id, NameRu, NameEn, Ease, Mode;
        public int Ms;
        public double Scale, DX, DY, Amp;
    }

    internal static class NativeAudio
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumerator { }

        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            int EnumAudioEndpoints(int dataFlow, int stateMask, out IntPtr devices);
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice device);
        }

        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            int Activate(ref Guid iid, int clsCtx, IntPtr activationParams, [MarshalAs(UnmanagedType.IUnknown)] out object iface);
        }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            int RegisterControlChangeNotify(IntPtr notify);
            int UnregisterControlChangeNotify(IntPtr notify);
            int GetChannelCount(out int count);
            int SetMasterVolumeLevel(float levelDB, ref Guid ctx);
            int SetMasterVolumeLevelScalar(float level, ref Guid ctx);
            int GetMasterVolumeLevel(out float levelDB);
            int GetMasterVolumeLevelScalar(out float level);
            int SetChannelVolumeLevel(int ch, float levelDB, ref Guid ctx);
            int SetChannelVolumeLevelScalar(int ch, float level, ref Guid ctx);
            int GetChannelVolumeLevel(int ch, out float levelDB);
            int GetChannelVolumeLevelScalar(int ch, out float level);
            int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid ctx);
            int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }

        private static readonly object _lock = new object();
        private static IAudioEndpointVolume _cachedVol;
        [ThreadStatic] private static StringBuilder _clsBuf;

        private static IAudioEndpointVolume GetVol(bool refresh)
        {
            lock (_lock)
            {
                if (_cachedVol != null && !refresh) return _cachedVol;
                if (_cachedVol != null)
                {
                    try { Marshal.ReleaseComObject(_cachedVol); } catch { }
                    _cachedVol = null;
                }
                var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
                IMMDevice dev = null;
                try
                {
                    Marshal.ThrowExceptionForHR(enumerator.GetDefaultAudioEndpoint(0, 1, out dev));
                    var iid = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");
                    object obj;
                    Marshal.ThrowExceptionForHR(dev.Activate(ref iid, 1, IntPtr.Zero, out obj));
                    _cachedVol = (IAudioEndpointVolume)obj;
                    return _cachedVol;
                }
                finally
                {
                    if (dev != null) try { Marshal.ReleaseComObject(dev); } catch { }
                    try { Marshal.ReleaseComObject(enumerator); } catch { }
                }
            }
        }

        public static float GetVolume()
        {
            for (int i = 0; i < 2; i++)
            {
                try { float v; GetVol(i == 1).GetMasterVolumeLevelScalar(out v); return v; }
                catch { }
            }
            return -1f;
        }

        public static void SetVolume(float v)
        {
            if (v < 0f) v = 0f; if (v > 1f) v = 1f;
            var ctx = Guid.Empty;
            for (int i = 0; i < 2; i++)
            {
                try { GetVol(i == 1).SetMasterVolumeLevelScalar(v, ref ctx); return; }
                catch { }
            }
        }

        public static bool GetMute()
        {
            for (int i = 0; i < 2; i++)
            {
                try { bool m; GetVol(i == 1).GetMute(out m); return m; }
                catch { }
            }
            return false;
        }

        public static void SetMute(bool m)
        {
            var ctx = Guid.Empty;
            for (int i = 0; i < 2; i++)
            {
                try { GetVol(i == 1).SetMute(m, ref ctx); return; }
                catch { }
            }
        }

        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, StringBuilder sb, int max);
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

        public static string GetForegroundClass()
        {
            try
            {
                var h = GetForegroundWindow();
                if (h == IntPtr.Zero) return "";
                if (_clsBuf == null) _clsBuf = new StringBuilder(256);
                _clsBuf.Length = 0;
                GetClassName(h, _clsBuf, _clsBuf.Capacity);
                return _clsBuf.ToString();
            }
            catch { return ""; }
        }

        public static long GetForegroundHwnd()
        {
            try { return GetForegroundWindow().ToInt64(); }
            catch { return 0L; }
        }

        public static uint GetForegroundPid()
        {
            try
            {
                var h = GetForegroundWindow();
                if (h == IntPtr.Zero) return 0;
                uint pid;
                GetWindowThreadProcessId(h, out pid);
                return pid;
            }
            catch { return 0; }
        }

        public static void CreateShortcut(string lnkPath, string targetPath, string args, int windowStyle, string description)
        {
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                object shell = Activator.CreateInstance(t);
                object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                Type st = sc.GetType();
                st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { targetPath });
                st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { PathIO.GetDirectoryName(targetPath) });
                st.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { targetPath + ",0" });
                st.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { description });
                if (!string.IsNullOrEmpty(args))
                    st.InvokeMember("Arguments", BindingFlags.SetProperty, null, sc, new object[] { args });
                if (windowStyle > 0)
                    st.InvokeMember("WindowStyle", BindingFlags.SetProperty, null, sc, new object[] { windowStyle });
                st.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
                Marshal.ReleaseComObject(sc);
                Marshal.ReleaseComObject(shell);
            }
            catch { }
        }
    }

    internal sealed class EchoWidgetController
    {
        private const string AppVersion = "1.0.0";
        private const string RepoSlug = "skuratovicalex-web/EchoWidget";
        private const string RepoUrl = "https://github.com/" + RepoSlug;

        private readonly string _exePath;
        private readonly string _dataDir;
        private readonly string _cfgFile;
        private readonly string _likesFile;
        private readonly string _historyFile;
        private readonly string _startupLnk;
        private readonly string _desktopLnk;
        private readonly uint _selfPid;

        private ConfigData _cfg = new ConfigData();
        private readonly List<LikeItem> _likes = new List<LikeItem>();
        private readonly List<HistoryItem> _history = new List<HistoryItem>();
        private const int HistoryMax = 50;

        private readonly Dictionary<string, ThemeSpec> _themes = new Dictionary<string, ThemeSpec>();
        private readonly string[] _themeOrder = { "mono", "light", "neon", "amber", "ocean" };
        private readonly Dictionary<string, BookmarkSpec> _bmColors = new Dictionary<string, BookmarkSpec>();
        private readonly string[] _bmOrder = { "white", "black", "red", "blue", "gold" };
        private readonly Dictionary<string, AnimSpec> _anims = new Dictionary<string, AnimSpec>();
        private readonly string[] _animOrder = { "silk", "fade", "float", "glide", "zoom", "bounce", "slide", "pop", "drop", "snap" };
        private readonly HashSet<string> _shellClasses = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "", "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "NotifyIconOverflowWindow", "DV2ControlHost" };

        private GlobalSystemMediaTransportControlsSessionManager _mgr;
        private GlobalSystemMediaTransportControlsSession _cachedSession;
        private GlobalSystemMediaTransportControlsSessionMediaProperties _cachedProps;
        private string _pinnedSessionId = "";
        private bool _pausedKeepPinned;
        private readonly HashSet<string> _bgPlayingAtPause = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private Window _win, _tabWin, _trayMenuWin;
        private Forms.NotifyIcon _tray;

        // UI references
        private Border _rootCard, _art, _volBadge, _tabBody;
        private Border[] _eqBars;
        private ScaleTransform _cardScale;
        private TranslateTransform _cardShift, _songShift, _tabShift;
        private TextBlock _appTxt, _songTxt, _artistTxt, _timeCur, _timeTot, _volBadgeTxt, _volPct, _tabArrow, _tabIcon;
        private Grid _songHost;
        private Slider _seek, _volSlider;
        private Button _shuffleBtn, _repeatBtn, _prevBtn, _playBtn, _nextBtn, _likeBtn, _volBtn, _muteBtn, _histBtn, _gearBtn, _hideBtn, _closeBtn;
        private Popup _volPopup;

        private DispatcherTimer _timer, _quickTimer, _eqTimer, _autoHideTimer, _shuffleSkipTimer;
        private readonly Random _rng = new Random();

        // Runtime state
        private string _trackKey = "", _curTitle = "", _curArtist = "", _curApp = "", _lastSrc = "", _lastMarqueeTitle = "";
        private string _lastStatus = "", _lastTrackKey = "", _repeatKey = "", _repeatApp = "";
        private double _lastEndSec, _lastPosSec, _trackStartSec, _trackEndSec;
        private long _trackStartTicks;
        private int _artTries, _autoBackTries, _activeAnimSeq, _shuffleStepsLeft, _repeatLoopCount, _lastVolPct = -1, _eqTick;
        private bool? _lastVolMuted;
        private bool _repeatTrack, _repeatNative, _shuffleOn, _shuffleNative, _shuffleInProgress;
        private bool _isSeeking, _volUpdating, _isHiddenByAuto, _manualHide, _isAnimatingClose, _modalOpen, _forcePropsRefresh = true;
        private long _manualPeekHwnd;
        private string _pendingAnimAction = "none", _pendingPreviewId = "";
        private DateTime _repeatSetAt = DateTime.MinValue, _shuffleSetAt = DateTime.MinValue;
        private DateTime _lastActionAt = DateTime.MinValue, _lastSkipAt = DateTime.MinValue;
        private DateTime _lastPropsAt = DateTime.MinValue, _playToggledAt = DateTime.MinValue;
        private DateTime _seekIgnoreUntil = DateTime.MinValue, _volPopupClosedAt = DateTime.MinValue;
        private DateTime _lastShuffleActionAt = DateTime.MinValue;
        private readonly List<string> _shuffleRecent = new List<string>();
        private BitmapImage _curArtRaw;
        private ImageBrush _artBrushColor, _artBrushGray;
        private readonly double[] _eqHeights = { 3, 3, 3, 3 };
        private readonly double[] _eqTargets = { 3, 3, 3, 3 };
        private readonly BrushConverter _bc = new BrushConverter();

        public EchoWidgetController(string exePath, bool isAutostart)
        {
            _exePath = exePath;
            _selfPid = (uint)Process.GetCurrentProcess().Id;

            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            _dataDir = PathIO.Combine(appData, "EchoWidget");
            string oldDir = PathIO.Combine(appData, "MusicWidget");
            _cfgFile = PathIO.Combine(_dataDir, "config.json");
            _likesFile = PathIO.Combine(_dataDir, "likes.json");
            _historyFile = PathIO.Combine(_dataDir, "history.json");
            _startupLnk = PathIO.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Echo Widget.lnk");
            _desktopLnk = PathIO.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "Echo Widget.lnk");

            Directory.CreateDirectory(_dataDir);
            if (!File.Exists(_cfgFile) && Directory.Exists(oldDir))
            {
                foreach (string fn in new[] { "config.json", "likes.json", "history.json" })
                {
                    string s = PathIO.Combine(oldDir, fn);
                    string d = PathIO.Combine(_dataDir, fn);
                    if (File.Exists(s) && !File.Exists(d))
                        try { File.Copy(s, d, false); } catch { }
                }
            }

            InitMetadata();
            LoadConfig();
            LoadLikes();
            LoadHistory();

            if (isAutostart && _cfg.Delay > 0)
                Thread.Sleep(_cfg.Delay * 1000);
        }

        private void InitMetadata()
        {
            _themes["mono"] = MakeTheme("mono", "Монохром (ч/б)", "Monochrome (B&W)", 16, "#FF000000", 0.55,
                "#F20A0A0A", "#44FFFFFF", "#FFFFFFFF", "#99FFFFFF", "#80FFFFFF", "#16FFFFFF", "#2EFFFFFF",
                "#24FFFFFF", "#38FFFFFF", "#D8FFFFFF", "#99FFFFFF", "#FFFFFFFF", "#FF000000", "#FFE2E2E2", "#FFC8C8C8",
                "#FFFFFFFF", "#33FFFFFF", "#FFFFFFFF", "#FF0A0A0A", "#F50A0A0A", "#FF141414", "#55FFFFFF", "#FF2E2E2E");
            _themes["light"] = MakeTheme("light", "Светлый (белый)", "Light (White)", 16, "#FF000000", 0.22,
                "#F5F7F7F8", "#2A000000", "#FF111111", "#99111111", "#70111111", "#14000000", "#20000000",
                "#16000000", "#26000000", "#CC111111", "#88111111", "#FF111111", "#FFFFFFFF", "#FF303030", "#FF484848",
                "#FF111111", "#28000000", "#FF111111", "#FFF7F7F8", "#F8F7F7F8", "#FFFFFFFF", "#40000000", "#FFE6E6E9");
            _themes["neon"] = MakeTheme("neon", "Неон", "Neon", 12, "#FF7C3AED", 0.45,
                "#F20D0A1A", "#66A855F7", "#FFF5F3FF", "#B3C4B5FD", "#88A78BFA", "#22A855F7", "#55A855F7",
                "#28A855F7", "#40A855F7", "#FFE9D5FF", "#AAA78BFA", "#FFA855F7", "#FFFFFFFF", "#FFC084FC", "#FF9333EA",
                "#FFF472B6", "#33A855F7", "#FF22D3EE", "#FF0D0A1A", "#F50D0A1A", "#FF17122B", "#66A855F7", "#FF2D2150");
            _themes["amber"] = MakeTheme("amber", "Графит и янтарь", "Amber Graphite", 14, "#FF000000", 0.58,
                "#F214110E", "#4CF59E0B", "#FFFFF7ED", "#B0D6C7B2", "#80A89B8C", "#1CF59E0B", "#38F59E0B",
                "#26F59E0B", "#38F59E0B", "#FFEFE2CF", "#A0BFA88E", "#FFF59E0B", "#FF14110E", "#FFFBBF24", "#FFD97706",
                "#FFF59E0B", "#33F59E0B", "#FFF59E0B", "#FF14110E", "#F514110E", "#FF1F1A15", "#55F59E0B", "#FF332718");
            _themes["ocean"] = MakeTheme("ocean", "Океан", "Ocean", 16, "#FF0284C7", 0.35,
                "#EE08121E", "#4C38BDF8", "#FFF0F9FF", "#A893C5FD", "#807DD3FC", "#1C38BDF8", "#3838BDF8",
                "#2638BDF8", "#3838BDF8", "#FFE0F2FE", "#997DD3FC", "#FF38BDF8", "#FF08121E", "#FF7DD3FC", "#FF0EA5E9",
                "#FF38BDF8", "#3338BDF8", "#FF38BDF8", "#FF08121E", "#F408121E", "#FF0E1D2F", "#5538BDF8", "#FF17314E");

            _bmColors["white"] = new BookmarkSpec { Id = "white", NameRu = "Белый", NameEn = "White", Bg = "#FFFFFFFF", Fg = "#FF111111", Border = "#66000000" };
            _bmColors["black"] = new BookmarkSpec { Id = "black", NameRu = "Чёрный", NameEn = "Black", Bg = "#FF0E0E10", Fg = "#FFFFFFFF", Border = "#88FFFFFF" };
            _bmColors["red"] = new BookmarkSpec { Id = "red", NameRu = "Красный", NameEn = "Red", Bg = "#FFEF4444", Fg = "#FFFFFFFF", Border = "#AAFFFFFF" };
            _bmColors["blue"] = new BookmarkSpec { Id = "blue", NameRu = "Синий", NameEn = "Blue", Bg = "#FF3B82F6", Fg = "#FFFFFFFF", Border = "#AAFFFFFF" };
            _bmColors["gold"] = new BookmarkSpec { Id = "gold", NameRu = "Янтарный", NameEn = "Amber", Bg = "#FFF59E0B", Fg = "#FF111111", Border = "#66000000" };

            _anims["silk"]   = new AnimSpec { Id = "silk",   NameRu = "1. Шёлк (очень плавно)",  NameEn = "1. Silk (ultra smooth)", Ms = 480, Ease = "Sine",        Mode = "InOut", Scale = 0.98, DX = 0,   DY = 10, Amp = 0 };
            _anims["fade"]   = new AnimSpec { Id = "fade",   NameRu = "2. Растворение (плавно)", NameEn = "2. Fade (smooth)",       Ms = 380, Ease = "Quadratic",   Mode = "InOut", Scale = 1.00, DX = 0,   DY = 0,  Amp = 0 };
            _anims["float"]  = new AnimSpec { Id = "float",  NameRu = "3. Всплытие (мягко)",     NameEn = "3. Float (soft)",        Ms = 360, Ease = "Cubic",       Mode = "InOut", Scale = 0.95, DX = 0,   DY = 22, Amp = 0 };
            _anims["glide"]  = new AnimSpec { Id = "glide",  NameRu = "4. Скольжение к краю",    NameEn = "4. Glide to edge",       Ms = 300, Ease = "Cubic",       Mode = "InOut", Scale = 0.97, DX = 96,  DY = 0,  Amp = 0 };
            _anims["zoom"]   = new AnimSpec { Id = "zoom",   NameRu = "5. Мягкое сжатие",        NameEn = "5. Soft zoom",           Ms = 280, Ease = "Cubic",       Mode = "InOut", Scale = 0.80, DX = 0,   DY = 0,  Amp = 0 };
            _anims["bounce"] = new AnimSpec { Id = "bounce", NameRu = "6. Пружина (упруго)",     NameEn = "6. Bounce (spring)",     Ms = 320, Ease = "Back",        Mode = "Out",   Scale = 0.88, DX = 0,   DY = 16, Amp = 0.45 };
            _anims["slide"]  = new AnimSpec { Id = "slide",  NameRu = "7. Быстрый сдвиг",        NameEn = "7. Fast slide",          Ms = 200, Ease = "Quartic",     Mode = "In",    Scale = 0.95, DX = 165, DY = 0,  Amp = 0 };
            _anims["pop"]    = new AnimSpec { Id = "pop",    NameRu = "8. Резкий хлопок",        NameEn = "8. Sharp pop",           Ms = 150, Ease = "Exponential", Mode = "In",    Scale = 0.65, DX = 0,   DY = 0,  Amp = 0 };
            _anims["drop"]   = new AnimSpec { Id = "drop",   NameRu = "9. Резкий бросок",        NameEn = "9. Crisp drop",          Ms = 130, Ease = "Quintic",     Mode = "In",    Scale = 0.92, DX = 0,   DY = 44, Amp = 0 };
            _anims["snap"]   = new AnimSpec { Id = "snap",   NameRu = "10. Мгновенно (резко)",   NameEn = "10. Snap (instant)",     Ms = 70,  Ease = "Linear",      Mode = "In",    Scale = 0.96, DX = 0,   DY = 0,  Amp = 0 };
        }

        private static ThemeSpec MakeTheme(string id, string ru, string en, int corner, string shadowColor, double shadowOp,
            string bg, string border, string textPri, string textSec, string textMut, string artBg, string artBorder,
            string hoverBg, string pressBg, string btnFg, string topBtnFg, string accentBg, string accentFg,
            string accentHover, string accentPress, string likeActive, string trackBg, string thumbFill, string thumbStroke,
            string dlgBg, string ctrlBg, string ctrlBorder, string selBg)
        {
            var t = new ThemeSpec { Id = id, NameRu = ru, NameEn = en, Corner = corner, ShadowColor = shadowColor, ShadowOpacity = shadowOp };
            t.Colors["T_Bg"] = bg; t.Colors["T_Border"] = border;
            t.Colors["T_TextPrimary"] = textPri; t.Colors["T_TextSecondary"] = textSec; t.Colors["T_TextMuted"] = textMut;
            t.Colors["T_ArtBg"] = artBg; t.Colors["T_ArtBorder"] = artBorder;
            t.Colors["T_HoverBg"] = hoverBg; t.Colors["T_PressBg"] = pressBg;
            t.Colors["T_BtnFg"] = btnFg; t.Colors["T_TopBtnFg"] = topBtnFg;
            t.Colors["T_AccentBg"] = accentBg; t.Colors["T_AccentFg"] = accentFg;
            t.Colors["T_AccentHover"] = accentHover; t.Colors["T_AccentPress"] = accentPress;
            t.Colors["T_LikeActiveFg"] = likeActive; t.Colors["T_TrackBg"] = trackBg;
            t.Colors["T_ThumbFill"] = thumbFill; t.Colors["T_ThumbStroke"] = thumbStroke;
            t.Colors["T_DlgBg"] = dlgBg; t.Colors["T_CtrlBg"] = ctrlBg;
            t.Colors["T_CtrlBorder"] = ctrlBorder; t.Colors["T_SelBg"] = selBg;
            return t;
        }

        private string T(string key)
        {
            bool en = string.Equals(_cfg.Lang, "en", StringComparison.OrdinalIgnoreCase);
            switch (key)
            {
                case "close": return en ? "Close" : "Закрыть";
                case "hideBtn": return en ? "Hide to bookmark" : "Свернуть в закладку";
                case "shuffleOff": return en ? "Shuffle: off" : "Перемешивание: выкл";
                case "shuffleOn": return en ? "Shuffle: on" : "Перемешивание: вкл";
                case "repeatOff": return en ? "Repeat track: off" : "Повтор песни: выкл";
                case "repeatOn": return en ? "Repeat track: on" : "Повтор песни: вкл";
                case "likeOff": return en ? "Like (right-click for list)" : "Нравится (ПКМ — избранное)";
                case "likeOn": return en ? "Liked (right-click for list)" : "В избранном (ПКМ — список)";
                case "volume": return en ? "Volume (scroll wheel / right-click to mute)" : "Громкость (колесо мыши / ПКМ — звук)";
                case "mute": return en ? "Mute" : "Выключить звук";
                case "unmute": return en ? "Unmute" : "Включить звук";
                case "none": return en ? "No active player" : "Нет активного плеера";
                case "silent": return en ? "Nothing is playing" : "Ничего не играет";
                case "turnOn": return en ? "Start some music" : "Включите музыку";
                case "playing": return en ? "Playing in: " : "Играет в: ";
                case "settings": return en ? "Settings" : "Настройки";
                case "theme": return en ? "Design" : "Дизайн";
                case "bwArt": return en ? "Black-and-white album covers" : "Чёрно-белые обложки треков";
                case "hideMode": return en ? "Hide widget" : "Прятать виджет";
                case "hideModeNo": return en ? "Do not hide (always visible)" : "Не прятать (всегда на экране)";
                case "hideModeYes": return en ? "Hide to bookmark (on other apps)" : "Прятать в закладку (при других окнах)";
                case "bookmarkColor": return en ? "Bookmark color" : "Цвет закладки";
                case "hideAnim": return en ? "Hide animation" : "Анимация скрытия";
                case "previewAnim": return en ? "Preview animation" : "Проверить анимацию";
                case "showWidget": return en ? "Show widget" : "Показать виджет";
                case "lang": return en ? "Language" : "Язык";
                case "auto": return en ? "Start with Windows" : "Запускать вместе с Windows";
                case "delay": return en ? "Autostart delay, seconds" : "Задержка при автозапуске, секунд";
                case "top": return en ? "Always on top" : "Поверх всех окон";
                case "lockPos": return en ? "Lock position (disable dragging)" : "Закрепить позицию (не перетаскивать)";
                case "lockShort": return en ? "Lock position" : "Закрепить позицию";
                case "autoHideShort": return en ? "Auto-hide" : "Автоскрытие";
                case "save": return en ? "Save" : "Сохранить";
                case "favBtn": return en ? "Favorites" : "Избранное";
                case "favTitle": return en ? "Liked tracks" : "Избранные треки";
                case "favEmpty": return en ? "No liked tracks yet.\nClick ♥ on a song you like." : "Список избранного пока пуст.\nНажмите ♥ на понравившейся песне.";
                case "histBtn": return en ? "History" : "История";
                case "histTitle": return en ? "Listening history" : "История прослушивания";
                case "histEmpty": return en ? "History is empty.\nPlay some music to log tracks here." : "История пока пуста.\nВключите музыку, чтобы треки появились здесь.";
                case "histSearch": return en ? "Search title or artist..." : "Поиск по названию или исполнителю...";
                case "copyAll": return en ? "Copy all" : "Копировать";
                case "copied": return en ? "Copied" : "Скопировано";
                case "exportBtn": return en ? "Export" : "Экспорт";
                case "exported": return en ? "Exported" : "Экспортировано";
                case "clearAll": return en ? "Clear" : "Очистить";
                case "remove": return en ? "Remove" : "Удалить";
                case "trayShow": return en ? "Show widget" : "Показать виджет";
                case "trayHide": return en ? "Hide to bookmark" : "Скрыть в закладку";
                case "trayExit": return en ? "Exit" : "Выход";
                case "resetPos": return en ? "Reset position" : "Сброс позиции";
                case "resetCfg": return en ? "Reset settings" : "Сброс настроек";
                case "rmLinks": return en ? "Remove shortcuts" : "Убрать ярлыки";
                case "confirmReset": return en ? "Reset all settings to defaults? Favorites and history will be kept." : "Сбросить все настройки к значениям по умолчанию? Избранное и история сохранятся.";
                case "linksRemoved": return en ? "Desktop and startup shortcuts have been removed." : "Ярлыки на рабочем столе и в автозапуске удалены.";
                case "checkUpd": return en ? "Check updates" : "Проверить обновления";
                case "updUpToDate": return en ? "Up to date" : "Актуальная версия";
                case "updNew": return en ? "Update available" : "Доступна версия";
                case "updFail": return en ? "Could not check updates" : "Не удалось проверить обновления";
                default: return key;
            }
        }

        private static T ReadJson<T>(string path) where T : class
        {
            if (!File.Exists(path)) return null;
            try
            {
                string raw = File.ReadAllText(path, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(raw)) return null;
                var ser = new DataContractJsonSerializer(typeof(T));
                using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(raw)))
                    return (T)ser.ReadObject(ms);
            }
            catch { return null; }
        }

        private static void WriteJson<T>(string path, T obj)
        {
            try
            {
                var ser = new DataContractJsonSerializer(typeof(T));
                using (var ms = new MemoryStream())
                {
                    ser.WriteObject(ms, obj);
                    File.WriteAllText(path, Encoding.UTF8.GetString(ms.ToArray()), Encoding.UTF8);
                }
            }
            catch { }
        }

        private void LoadConfig()
        {
            var loaded = ReadJson<ConfigData>(_cfgFile);
            if (loaded != null) _cfg = loaded;
            if (string.IsNullOrEmpty(_cfg.Theme) || !_themes.ContainsKey(_cfg.Theme)) _cfg.Theme = "mono";
            if (string.IsNullOrEmpty(_cfg.BookmarkColor) || !_bmColors.ContainsKey(_cfg.BookmarkColor)) _cfg.BookmarkColor = "white";
            if (string.IsNullOrEmpty(_cfg.HideAnim) || !_anims.ContainsKey(_cfg.HideAnim)) _cfg.HideAnim = "float";
            if (_cfg.Lang != "en" && _cfg.Lang != "ru") _cfg.Lang = "ru";
        }
        private void SaveConfig() { WriteJson(_cfgFile, _cfg); }

        [DataContract]
        private class WrappedList<T>
        {
            [DataMember(Name = "value")] public List<T> Value = null;
        }

        private static List<T> ReadJsonList<T>(string path)
        {
            if (!File.Exists(path)) return null;
            try
            {
                string raw = File.ReadAllText(path, Encoding.UTF8);
                if (string.IsNullOrWhiteSpace(raw)) return null;
                string trimmed = raw.TrimStart();
                byte[] bytes = Encoding.UTF8.GetBytes(trimmed);
                if (trimmed.StartsWith("["))
                {
                    var ser = new DataContractJsonSerializer(typeof(List<T>));
                    using (var ms = new MemoryStream(bytes))
                        return (List<T>)ser.ReadObject(ms);
                }
                if (trimmed.StartsWith("{"))
                {
                    var ser = new DataContractJsonSerializer(typeof(WrappedList<T>));
                    using (var ms = new MemoryStream(bytes))
                    {
                        var wrapped = (WrappedList<T>)ser.ReadObject(ms);
                        if (wrapped != null && wrapped.Value != null) return wrapped.Value;
                    }
                    // Single object fallback
                    var serOne = new DataContractJsonSerializer(typeof(T));
                    using (var ms = new MemoryStream(bytes))
                    {
                        var one = (T)serOne.ReadObject(ms);
                        if (one != null) return new List<T> { one };
                    }
                }
                return null;
            }
            catch { return null; }
        }

        private void LoadLikes()
        {
            _likes.Clear();
            var arr = ReadJsonList<LikeItem>(_likesFile);
            if (arr == null) return;
            foreach (var it in arr)
            {
                if (it == null || string.IsNullOrEmpty(it.Title)) continue;
                if (string.IsNullOrEmpty(it.Key)) it.Key = MakeKey(it.Title, it.Artist);
                _likes.Add(it);
            }
        }
        private void SaveLikes() { WriteJson(_likesFile, _likes); }

        private void LoadHistory()
        {
            _history.Clear();
            var arr = ReadJsonList<HistoryItem>(_historyFile);
            if (arr == null) return;
            foreach (var it in arr)
            {
                if (it == null || string.IsNullOrEmpty(it.Title)) continue;
                if (string.IsNullOrEmpty(it.Id)) it.Id = Guid.NewGuid().ToString("N");
                if (string.IsNullOrEmpty(it.Key)) it.Key = MakeKey(it.Title, it.Artist);
                _history.Add(it);
            }
        }
        private void SaveHistory() { WriteJson(_historyFile, _history); }

        private static string MakeKey(string title, string artist) { return ((title ?? "") + "|" + (artist ?? "")).Trim().ToLowerInvariant(); }

        private SolidColorBrush NewBrush(string hex)
        {
            var b = (SolidColorBrush)_bc.ConvertFromString(hex);
            if (b.CanFreeze) b.Freeze();
            return b;
        }

        private void ApplyTheme(Window target, string themeId)
        {
            ThemeSpec th;
            if (!_themes.TryGetValue(themeId ?? "mono", out th)) th = _themes["mono"];
            foreach (var kv in th.Colors) target.Resources[kv.Key] = NewBrush(kv.Value);
            var card = target.FindName("RootCard") as Border;
            if (card != null)
            {
                card.CornerRadius = new CornerRadius(th.Corner);
                var fx = card.Effect as DropShadowEffect;
                if (fx != null)
                {
                    fx.Color = (Color)ColorConverter.ConvertFromString(th.ShadowColor);
                    fx.Opacity = th.ShadowOpacity;
                }
            }
        }

        private static Window LoadXaml(string xaml)
        {
            using (var sr = new StringReader(xaml))
            using (var xr = XmlReader.Create(sr))
                return (Window)XamlReader.Load(xr);
        }

        private static T AwaitWinRt<T>(Windows.Foundation.IAsyncOperation<T> op, int timeoutMs = 2500)
        {
            if (op == null) return default(T);
            var tcs = new TaskCompletionSource<T>();
            op.Completed = delegate(Windows.Foundation.IAsyncOperation<T> info, Windows.Foundation.AsyncStatus status)
            {
                if (status == Windows.Foundation.AsyncStatus.Completed)
                {
                    try { tcs.TrySetResult(info.GetResults()); }
                    catch { tcs.TrySetResult(default(T)); }
                }
                else
                {
                    tcs.TrySetResult(default(T));
                }
            };
            try
            {
                return tcs.Task.Wait(timeoutMs) ? tcs.Task.Result : default(T);
            }
            catch
            {
                return default(T);
            }
        }

        public void Run()
        {
            try
            {
                _mgr = AwaitWinRt(GlobalSystemMediaTransportControlsSessionManager.RequestAsync(), 4000);
            }
            catch { }

            BuildMainWindow();
            BuildBookmarkWindow();
            BuildTrayIcon();

            if (!_cfg.DesktopShortcutCreated && File.Exists(_exePath))
            {
                NativeAudio.CreateShortcut(_desktopLnk, _exePath, null, 0, "Echo Widget");
                _cfg.DesktopShortcutCreated = true;
                SaveConfig();
            }

            SetLang();

            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += (s, e) => Refresh();
            _timer.Start();

            _quickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
            _quickTimer.Tick += (s, e) => { _quickTimer.Stop(); Refresh(); };

            _shuffleSkipTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(110) };
            _shuffleSkipTimer.Tick += OnShuffleSkipTick;

            _eqTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(110) };
            _eqTimer.Tick += (s, e) => StepEqualizer();

            _autoHideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            _autoHideTimer.Tick += (s, e) => CheckAutoHide();
            if (_cfg.AutoHide) _autoHideTimer.Start();

            _win.Closing += (s, e) =>
            {
                _cfg.Left = _win.Left;
                _cfg.Top = _win.Top;
                SaveConfig();
                CloseTrayMenu();
                try { _tray.Visible = false; _tray.Dispose(); } catch { }
                try { _tabWin.Close(); } catch { }
            };
            _win.Closed += (s, e) => Dispatcher.CurrentDispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
            _win.Loaded += (s, e) =>
            {
                _win.Opacity = 0;
                _cardScale.ScaleX = 0.94; _cardScale.ScaleY = 0.94;
                _cardShift.Y = 12;
                AnimateWidget(true, false, null, "none");
                UpdateMarquee(true);
            };

            Refresh();
            _win.Show();
            Dispatcher.Run();
        }

        private void BuildMainWindow()
        {
            const string xaml = @"
<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
        xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
        Width='500' Height='186' WindowStyle='None' AllowsTransparency='True'
        Background='Transparent' ShowInTaskbar='False' ResizeMode='NoResize'>
 <Window.Resources>
  <Style x:Key='IconBtn' TargetType='Button'>
   <Setter Property='Background' Value='Transparent'/>
   <Setter Property='Foreground' Value='{DynamicResource T_BtnFg}'/>
   <Setter Property='FontFamily' Value='Segoe MDL2 Assets'/>
   <Setter Property='FontSize' Value='15'/>
   <Setter Property='Width' Value='36'/><Setter Property='Height' Value='32'/>
   <Setter Property='Cursor' Value='Hand'/><Setter Property='BorderThickness' Value='0'/><Setter Property='Focusable' Value='False'/>
   <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
    <Border x:Name='b' Background='{TemplateBinding Background}' CornerRadius='9'>
     <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
    </Border>
    <ControlTemplate.Triggers>
     <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource T_HoverBg}'/><Setter Property='Foreground' Value='{DynamicResource T_TextPrimary}'/></Trigger>
     <Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource T_PressBg}'/></Trigger>
    </ControlTemplate.Triggers>
   </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='TopBtn' TargetType='Button' BasedOn='{StaticResource IconBtn}'>
   <Setter Property='Foreground' Value='{DynamicResource T_TopBtnFg}'/>
   <Setter Property='Width' Value='24'/><Setter Property='Height' Value='22'/><Setter Property='FontSize' Value='11.5'/>
  </Style>
  <Style x:Key='PlayBtn' TargetType='Button'>
   <Setter Property='Background' Value='{DynamicResource T_AccentBg}'/><Setter Property='Foreground' Value='{DynamicResource T_AccentFg}'/>
   <Setter Property='FontFamily' Value='Segoe MDL2 Assets'/><Setter Property='FontSize' Value='15'/>
   <Setter Property='Width' Value='46'/><Setter Property='Height' Value='34'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Focusable' Value='False'/>
   <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
    <Border x:Name='b' Background='{TemplateBinding Background}' CornerRadius='17'>
     <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
    </Border>
    <ControlTemplate.Triggers>
     <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource T_AccentHover}'/></Trigger>
     <Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource T_AccentPress}'/></Trigger>
    </ControlTemplate.Triggers>
   </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='PillToggleBtn' TargetType='Button'>
   <Setter Property='Background' Value='Transparent'/><Setter Property='Foreground' Value='{DynamicResource T_TextMuted}'/>
   <Setter Property='FontFamily' Value='Segoe MDL2 Assets'/><Setter Property='FontSize' Value='14'/>
   <Setter Property='Width' Value='33'/><Setter Property='Height' Value='32'/><Setter Property='Cursor' Value='Hand'/>
   <Setter Property='Focusable' Value='False'/><Setter Property='Tag' Value='Off'/>
   <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
    <Border x:Name='b' Background='{TemplateBinding Background}' BorderBrush='Transparent' BorderThickness='1' CornerRadius='9'>
     <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
    </Border>
    <ControlTemplate.Triggers>
     <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource T_HoverBg}'/><Setter Property='Foreground' Value='{DynamicResource T_TextPrimary}'/></Trigger>
     <Trigger Property='Tag' Value='On'><Setter TargetName='b' Property='Background' Value='{DynamicResource T_AccentBg}'/><Setter TargetName='b' Property='BorderBrush' Value='{DynamicResource T_AccentBg}'/><Setter Property='Foreground' Value='{DynamicResource T_AccentFg}'/></Trigger>
     <MultiTrigger><MultiTrigger.Conditions><Condition Property='Tag' Value='On'/><Condition Property='IsMouseOver' Value='True'/></MultiTrigger.Conditions>
      <Setter TargetName='b' Property='Background' Value='{DynamicResource T_AccentHover}'/><Setter TargetName='b' Property='BorderBrush' Value='{DynamicResource T_AccentHover}'/><Setter Property='Foreground' Value='{DynamicResource T_AccentFg}'/>
     </MultiTrigger>
     <Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.8'/></Trigger>
    </ControlTemplate.Triggers>
   </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='LikeBtn' TargetType='Button'>
   <Setter Property='Background' Value='Transparent'/><Setter Property='Foreground' Value='{DynamicResource T_TextMuted}'/>
   <Setter Property='FontFamily' Value='Segoe MDL2 Assets'/><Setter Property='FontSize' Value='14'/>
   <Setter Property='Width' Value='33'/><Setter Property='Height' Value='32'/><Setter Property='Cursor' Value='Hand'/>
   <Setter Property='Focusable' Value='False'/><Setter Property='Tag' Value='Off'/>
   <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
    <Border x:Name='b' Background='{TemplateBinding Background}' CornerRadius='9'>
     <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/>
    </Border>
    <ControlTemplate.Triggers>
     <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource T_HoverBg}'/><Setter Property='Foreground' Value='{DynamicResource T_TextPrimary}'/></Trigger>
     <Trigger Property='Tag' Value='On'><Setter Property='Foreground' Value='{DynamicResource T_LikeActiveFg}'/></Trigger>
     <MultiTrigger><MultiTrigger.Conditions><Condition Property='Tag' Value='On'/><Condition Property='IsMouseOver' Value='True'/></MultiTrigger.Conditions>
      <Setter TargetName='b' Property='Background' Value='{DynamicResource T_HoverBg}'/><Setter Property='Foreground' Value='{DynamicResource T_LikeActiveFg}'/>
     </MultiTrigger>
     <Trigger Property='IsEnabled' Value='False'><Setter TargetName='b' Property='Opacity' Value='0.35'/><Setter Property='Cursor' Value='Arrow'/></Trigger>
    </ControlTemplate.Triggers>
   </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='SeekSlider' TargetType='Slider'>
   <Setter Property='Height' Value='14'/><Setter Property='Cursor' Value='Hand'/><Setter Property='Focusable' Value='False'/>
   <Setter Property='IsMoveToPointEnabled' Value='True'/><Setter Property='Minimum' Value='0'/><Setter Property='Maximum' Value='100'/><Setter Property='Value' Value='0'/>
   <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Slider'>
    <Grid x:Name='root' Background='Transparent' VerticalAlignment='Center' Height='14'>
     <Track x:Name='PART_Track'>
      <Track.DecreaseRepeatButton><RepeatButton Command='{x:Null}' Focusable='False' Cursor='Hand'>
       <RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Grid Background='Transparent' Height='14'><Border Height='3' CornerRadius='1.5' Background='{DynamicResource T_AccentBg}' VerticalAlignment='Center'/></Grid></ControlTemplate></RepeatButton.Template>
      </RepeatButton></Track.DecreaseRepeatButton>
      <Track.IncreaseRepeatButton><RepeatButton Command='{x:Null}' Focusable='False' Cursor='Hand'>
       <RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Grid Background='Transparent' Height='14'><Border Height='3' CornerRadius='1.5' Background='{DynamicResource T_TrackBg}' VerticalAlignment='Center'/></Grid></ControlTemplate></RepeatButton.Template>
      </RepeatButton></Track.IncreaseRepeatButton>
      <Track.Thumb><Thumb Focusable='False' Cursor='Hand'>
       <Thumb.Template><ControlTemplate TargetType='Thumb'>
        <Grid Width='12' Height='12' Background='Transparent'><Ellipse x:Name='dot' Width='10' Height='10' Fill='{DynamicResource T_ThumbFill}' Stroke='{DynamicResource T_ThumbStroke}' StrokeThickness='1'/></Grid>
        <ControlTemplate.Triggers>
         <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='dot' Property='Width' Value='12'/><Setter TargetName='dot' Property='Height' Value='12'/></Trigger>
         <Trigger Property='IsDragging' Value='True'><Setter TargetName='dot' Property='Width' Value='12'/><Setter TargetName='dot' Property='Height' Value='12'/><Setter TargetName='dot' Property='Opacity' Value='0.85'/></Trigger>
        </ControlTemplate.Triggers>
       </ControlTemplate></Thumb.Template>
      </Thumb></Track.Thumb>
     </Track>
    </Grid>
    <ControlTemplate.Triggers><Trigger Property='IsEnabled' Value='False'><Setter TargetName='root' Property='Opacity' Value='0.35'/><Setter Property='Cursor' Value='Arrow'/></Trigger></ControlTemplate.Triggers>
   </ControlTemplate></Setter.Value></Setter>
  </Style>
 </Window.Resources>
 <Border x:Name='RootCard' Margin='8' CornerRadius='16' Background='{DynamicResource T_Bg}' BorderBrush='{DynamicResource T_Border}' BorderThickness='1' Padding='15,12' RenderTransformOrigin='0.5,0.5'>
  <Border.RenderTransform><TransformGroup><ScaleTransform x:Name='CardScale' ScaleX='1' ScaleY='1'/><TranslateTransform x:Name='CardShift' X='0' Y='0'/></TransformGroup></Border.RenderTransform>
  <Border.Effect><DropShadowEffect Color='#FF000000' BlurRadius='12' ShadowDepth='2' Opacity='0.55'/></Border.Effect>
  <DockPanel>
   <Border DockPanel.Dock='Left' Width='110' Height='110' CornerRadius='12' Background='{DynamicResource T_ArtBg}' BorderBrush='{DynamicResource T_ArtBorder}' BorderThickness='1' Margin='0,0,14,0' VerticalAlignment='Center'>
    <Grid>
     <TextBlock Text='&#xE8D6;' FontFamily='Segoe MDL2 Assets' FontSize='36' Foreground='{DynamicResource T_TextMuted}' HorizontalAlignment='Center' VerticalAlignment='Center'/>
     <Border x:Name='Art' CornerRadius='11'/>
    </Grid>
   </Border>
   <StackPanel VerticalAlignment='Center'>
    <DockPanel>
     <Button x:Name='Close' DockPanel.Dock='Right' Style='{StaticResource TopBtn}' Content='&#xE8BB;' FontSize='10' Width='22'/>
     <Button x:Name='HideBtn' DockPanel.Dock='Right' Style='{StaticResource TopBtn}' Content='&#xE921;' FontSize='10' Width='22' Margin='0,0,1,0'/>
     <Button x:Name='Gear' DockPanel.Dock='Right' Style='{StaticResource TopBtn}' Content='&#xE713;' Margin='0,0,1,0'/>
     <Button x:Name='HistoryBtn' DockPanel.Dock='Right' Style='{StaticResource TopBtn}' Content='&#xE81C;' Margin='0,0,1,0'/>
     <Border x:Name='VolBadge' DockPanel.Dock='Right' Background='{DynamicResource T_CtrlBg}' BorderBrush='{DynamicResource T_ArtBorder}' BorderThickness='1' CornerRadius='8' Padding='6,1' Margin='0,0,5,0' VerticalAlignment='Center' Opacity='0'>
      <TextBlock x:Name='VolBadgeTxt' Text='100%' FontSize='9.5' FontWeight='SemiBold' Foreground='{DynamicResource T_TextPrimary}'/>
     </Border>
     <StackPanel Orientation='Horizontal' VerticalAlignment='Center' Margin='0,0,6,0'>
      <Border x:Name='Eq1' Width='2.5' Height='3' CornerRadius='1.25' Background='{DynamicResource T_AccentBg}' VerticalAlignment='Bottom' Margin='0,0,2,0'/>
      <Border x:Name='Eq2' Width='2.5' Height='3' CornerRadius='1.25' Background='{DynamicResource T_AccentBg}' VerticalAlignment='Bottom' Margin='0,0,2,0'/>
      <Border x:Name='Eq3' Width='2.5' Height='3' CornerRadius='1.25' Background='{DynamicResource T_AccentBg}' VerticalAlignment='Bottom' Margin='0,0,2,0'/>
      <Border x:Name='Eq4' Width='2.5' Height='3' CornerRadius='1.25' Background='{DynamicResource T_AccentBg}' VerticalAlignment='Bottom'/>
     </StackPanel>
     <TextBlock x:Name='App' Foreground='{DynamicResource T_TextSecondary}' FontSize='11' VerticalAlignment='Center' TextTrimming='CharacterEllipsis'/>
    </DockPanel>
    <Grid x:Name='SongHost' ClipToBounds='True' Height='22' Margin='0,4,0,0'>
     <Canvas Height='22' HorizontalAlignment='Left'>
      <TextBlock x:Name='Song' Foreground='{DynamicResource T_TextPrimary}' FontSize='15.5' FontWeight='SemiBold' Canvas.Left='0' Canvas.Top='0'>
       <TextBlock.RenderTransform><TranslateTransform x:Name='SongShift' X='0'/></TextBlock.RenderTransform>
      </TextBlock>
     </Canvas>
    </Grid>
    <TextBlock x:Name='Artist' Foreground='{DynamicResource T_TextSecondary}' FontSize='12' Margin='0,1,0,0' TextTrimming='CharacterEllipsis'/>
    <StackPanel Margin='0,7,0,0'>
     <Slider x:Name='Seek' Style='{StaticResource SeekSlider}' IsEnabled='False'/>
     <DockPanel Margin='0,1,0,0'>
      <TextBlock x:Name='TimeTot' DockPanel.Dock='Right' Text='0:00' FontSize='10' Foreground='{DynamicResource T_TextMuted}'/>
      <TextBlock x:Name='TimeCur' Text='0:00' FontSize='10' Foreground='{DynamicResource T_TextMuted}'/>
     </DockPanel>
    </StackPanel>
    <StackPanel Orientation='Horizontal' HorizontalAlignment='Center' Margin='0,4,0,0'>
     <Button x:Name='Shuffle' Style='{StaticResource PillToggleBtn}' Content='&#xE8B1;' Margin='0,0,4,0'/>
     <Button x:Name='Repeat' Style='{StaticResource PillToggleBtn}' Content='&#xE8EE;' Margin='0,0,6,0'/>
     <Button x:Name='Prev' Style='{StaticResource IconBtn}' Content='&#xE892;' Margin='0,0,3,0'/>
     <Button x:Name='Play' Style='{StaticResource PlayBtn}' Content='&#xE768;' Margin='0,0,3,0'/>
     <Button x:Name='Next' Style='{StaticResource IconBtn}' Content='&#xE893;' Margin='0,0,6,0'/>
     <Button x:Name='Like' Style='{StaticResource LikeBtn}' Content='&#xEB51;' IsEnabled='False' Margin='0,0,4,0'/>
     <Button x:Name='VolBtn' Style='{StaticResource IconBtn}' Content='&#xE995;' Width='33' FontSize='14' Foreground='{DynamicResource T_TextSecondary}'/>
    </StackPanel>
    <Popup x:Name='VolPopup' PlacementTarget='{Binding ElementName=VolBtn}' Placement='Top' VerticalOffset='-8' HorizontalOffset='-108' StaysOpen='False' AllowsTransparency='True' PopupAnimation='Fade'>
     <Border Background='{DynamicResource T_DlgBg}' BorderBrush='{DynamicResource T_Border}' BorderThickness='1' CornerRadius='12' Padding='10,7'>
      <Border.Effect><DropShadowEffect Color='#FF000000' BlurRadius='10' ShadowDepth='2' Opacity='0.5'/></Border.Effect>
      <StackPanel Orientation='Horizontal' VerticalAlignment='Center'>
       <Button x:Name='MuteBtn' Style='{StaticResource TopBtn}' Content='&#xE995;' Width='26' Height='24' FontSize='13' Margin='0,0,6,0'/>
       <Slider x:Name='VolSlider' Style='{StaticResource SeekSlider}' Width='110' Minimum='0' Maximum='100' Value='100' VerticalAlignment='Center'/>
       <TextBlock x:Name='VolPct' Text='100%' FontSize='10.5' FontWeight='SemiBold' Foreground='{DynamicResource T_TextPrimary}' Width='34' TextAlignment='Right' VerticalAlignment='Center' Margin='6,0,0,0'/>
      </StackPanel>
     </Border>
    </Popup>
   </StackPanel>
  </DockPanel>
 </Border>
</Window>";

            _win = LoadXaml(xaml);
            _rootCard = (Border)_win.FindName("RootCard");
            _cardScale = (ScaleTransform)_win.FindName("CardScale");
            _cardShift = (TranslateTransform)_win.FindName("CardShift");
            _art = (Border)_win.FindName("Art");
            _eqBars = new[] { (Border)_win.FindName("Eq1"), (Border)_win.FindName("Eq2"), (Border)_win.FindName("Eq3"), (Border)_win.FindName("Eq4") };
            _appTxt = (TextBlock)_win.FindName("App");
            _songHost = (Grid)_win.FindName("SongHost");
            _songTxt = (TextBlock)_win.FindName("Song");
            _songShift = (TranslateTransform)_win.FindName("SongShift");
            _artistTxt = (TextBlock)_win.FindName("Artist");
            _seek = (Slider)_win.FindName("Seek");
            _timeCur = (TextBlock)_win.FindName("TimeCur");
            _timeTot = (TextBlock)_win.FindName("TimeTot");
            _volBadge = (Border)_win.FindName("VolBadge");
            _volBadgeTxt = (TextBlock)_win.FindName("VolBadgeTxt");
            _shuffleBtn = (Button)_win.FindName("Shuffle");
            _repeatBtn = (Button)_win.FindName("Repeat");
            _prevBtn = (Button)_win.FindName("Prev");
            _playBtn = (Button)_win.FindName("Play");
            _nextBtn = (Button)_win.FindName("Next");
            _likeBtn = (Button)_win.FindName("Like");
            _volBtn = (Button)_win.FindName("VolBtn");
            _volPopup = (Popup)_win.FindName("VolPopup");
            _muteBtn = (Button)_win.FindName("MuteBtn");
            _volSlider = (Slider)_win.FindName("VolSlider");
            _volPct = (TextBlock)_win.FindName("VolPct");
            _histBtn = (Button)_win.FindName("HistoryBtn");
            _gearBtn = (Button)_win.FindName("Gear");
            _hideBtn = (Button)_win.FindName("HideBtn");
            _closeBtn = (Button)_win.FindName("Close");

            ApplyTheme(_win, _cfg.Theme);

            _win.Left = _cfg.Left;
            _win.Top = _cfg.Top;
            _win.Topmost = _cfg.Topmost;
            if (_win.Left < SystemParameters.VirtualScreenLeft ||
                _win.Left > SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 100 ||
                _win.Top < SystemParameters.VirtualScreenTop ||
                _win.Top > SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 50)
            {
                _win.Left = 100; _win.Top = 100;
            }

            // Events
            _seek.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent, new MouseButtonEventHandler((s, e) => { if (_seek.IsEnabled) _isSeeking = true; }), true);
            _seek.AddHandler(UIElement.PreviewMouseLeftButtonUpEvent, new MouseButtonEventHandler((s, e) => CommitSeek()), true);
            _seek.LostMouseCapture += (s, e) => { if (_isSeeking) CommitSeek(); };
            _seek.ValueChanged += (s, e) => { if (_isSeeking && _trackEndSec > 0) _timeCur.Text = FormatTime(_seek.Value); };

            _volPopup.Closed += (s, e) => _volPopupClosedAt = DateTime.UtcNow;
            _volBtn.Click += (s, e) =>
            {
                if ((DateTime.UtcNow - _volPopupClosedAt).TotalMilliseconds < 250) return;
                _volPopup.IsOpen = true;
                SyncVolumeUI(false);
            };
            _volBtn.MouseRightButtonUp += (s, e) => ToggleMute(true);
            _muteBtn.Click += (s, e) => ToggleMute(false);
            _volSlider.ValueChanged += (s, e) => { if (!_volUpdating) SetVolumePercent((int)Math.Round(_volSlider.Value), false); };

            _win.PreviewMouseWheel += (s, e) =>
            {
                int step = (Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? 1 : 4;
                int delta = e.Delta > 0 ? step : -step;
                int cur = (int)Math.Round(NativeAudio.GetVolume() * 100);
                SetVolumePercent(cur + delta, true);
                e.Handled = true;
            };

            _hideBtn.Click += (s, e) => RequestManualHide();
            _closeBtn.Click += (s, e) => RequestSmoothClose();
            _shuffleBtn.Click += (s, e) => ToggleShuffle();
            _repeatBtn.Click += (s, e) => ToggleRepeat();
            _likeBtn.Click += (s, e) => ToggleLike();
            _likeBtn.MouseRightButtonUp += (s, e) => ShowListDialog(false);
            _histBtn.Click += (s, e) => ShowListDialog(true);
            _gearBtn.Click += (s, e) => ShowSettings();
            _prevBtn.Click += (s, e) => OnPrevClick();
            _nextBtn.Click += (s, e) => OnNextClick();
            _playBtn.Click += (s, e) => OnPlayPauseClick();
            _win.MouseLeftButtonDown += (s, e) =>
            {
                if (_cfg.LockPos || _seek.IsMouseOver || _volPopup.IsMouseOver) return;
                try { _win.DragMove(); } catch { }
            };
        }

        private void BuildBookmarkWindow()
        {
            const string tabXaml = @"
<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
        xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
        Width='64' Height='138' WindowStyle='None' AllowsTransparency='True'
        Background='Transparent' ShowInTaskbar='False' ResizeMode='NoResize'
        Topmost='True' Visibility='Hidden'>
 <Border x:Name='TabBody' Width='38' Height='116' CornerRadius='16,0,0,16'
         Background='#FFFFFFFF' BorderBrush='#66000000' BorderThickness='2,2,0,2'
         HorizontalAlignment='Right' VerticalAlignment='Center' Cursor='Hand'>
  <Border.RenderTransform><TranslateTransform x:Name='TabShift' X='0' Y='0'/></Border.RenderTransform>
  <Border.Effect><DropShadowEffect Color='#FF000000' BlurRadius='14' ShadowDepth='2' Opacity='0.65'/></Border.Effect>
  <StackPanel VerticalAlignment='Center' HorizontalAlignment='Center'>
   <TextBlock x:Name='TabArrow' Text='&#xE76B;' FontFamily='Segoe MDL2 Assets' FontSize='12' Foreground='#FF111111' HorizontalAlignment='Center' Margin='0,0,0,7' Opacity='0.85'/>
   <TextBlock x:Name='TabIcon' Text='&#xE8D6;' FontFamily='Segoe MDL2 Assets' FontSize='19' Foreground='#FF111111' HorizontalAlignment='Center'/>
  </StackPanel>
 </Border>
</Window>";
            _tabWin = LoadXaml(tabXaml);
            _tabBody = (Border)_tabWin.FindName("TabBody");
            _tabShift = (TranslateTransform)_tabWin.FindName("TabShift");
            _tabArrow = (TextBlock)_tabWin.FindName("TabArrow");
            _tabIcon = (TextBlock)_tabWin.FindName("TabIcon");
            ApplyBookmarkColor(_cfg.BookmarkColor);

            _tabBody.MouseEnter += (s, e) =>
            {
                var anim = new DoubleAnimation(_tabBody.ActualWidth, 46, new Duration(TimeSpan.FromMilliseconds(120)))
                    { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                _tabBody.BeginAnimation(FrameworkElement.WidthProperty, anim);
            };
            _tabBody.MouseLeave += (s, e) =>
            {
                var anim = new DoubleAnimation(_tabBody.ActualWidth, 38, new Duration(TimeSpan.FromMilliseconds(140)))
                    { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                _tabBody.BeginAnimation(FrameworkElement.WidthProperty, anim);
            };
            _tabBody.MouseLeftButtonDown += (s, e) => RestoreFromBookmark();
        }

        private void ApplyBookmarkColor(string colorId)
        {
            BookmarkSpec c;
            if (!_bmColors.TryGetValue(colorId ?? "white", out c)) c = _bmColors["white"];
            var fg = NewBrush(c.Fg);
            _tabBody.Background = NewBrush(c.Bg);
            _tabBody.BorderBrush = NewBrush(c.Border);
            _tabArrow.Foreground = fg;
            _tabIcon.Foreground = fg;
            _tabBody.ToolTip = T("showWidget");
        }

        private void GetDpi(out double dpiX, out double dpiY)
        {
            dpiX = 1.0; dpiY = 1.0;
            var src = PresentationSource.FromVisual(_win);
            if (src != null && src.CompositionTarget != null)
            {
                dpiX = src.CompositionTarget.TransformToDevice.M11;
                dpiY = src.CompositionTarget.TransformToDevice.M22;
            }
        }

        private void ShowBookmarkTab()
        {
            double dpiX, dpiY;
            GetDpi(out dpiX, out dpiY);
            var pt = new Drawing.Point((int)((_win.Left + _win.Width / 2) * dpiX), (int)((_win.Top + _win.Height / 2) * dpiY));
            var wa = Forms.Screen.FromPoint(pt).WorkingArea;
            double waTop = wa.Top / dpiY, waRight = wa.Right / dpiX, waBottom = wa.Bottom / dpiY;

            _tabWin.Left = waRight - _tabWin.Width;
            double idealTop = _win.Top + (_win.Height - _tabWin.Height) / 2.0;
            _tabWin.Top = Math.Max(waTop + 8, Math.Min(waBottom - _tabWin.Height - 8, idealTop));

            ApplyBookmarkColor(_cfg.BookmarkColor);
            _tabBody.BeginAnimation(FrameworkElement.WidthProperty, null);
            _tabBody.Width = 38;
            _tabWin.Topmost = true;
            if (!_tabWin.IsVisible) _tabWin.Show();
            _tabWin.Visibility = Visibility.Visible;
            _tabWin.Opacity = 0;
            _tabShift.X = 42;

            var dur = new Duration(TimeSpan.FromMilliseconds(240));
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            _tabShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(42, 0, dur) { EasingFunction = ease });
            _tabWin.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, dur) { EasingFunction = ease });
        }

        private void HideBookmarkTab()
        {
            if (_tabWin.Visibility != Visibility.Visible) return;
            var dur = new Duration(TimeSpan.FromMilliseconds(150));
            var fade = new DoubleAnimation(_tabWin.Opacity, 0, dur);
            fade.Completed += (s, e) => { if (!_isHiddenByAuto) _tabWin.Visibility = Visibility.Hidden; };
            _tabShift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(_tabShift.X, 42, dur));
            _tabWin.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        private void RestoreFromBookmark()
        {
            _manualHide = false;
            _manualPeekHwnd = NativeAudio.GetForegroundHwnd();
            _isHiddenByAuto = false;
            HideBookmarkTab();
            AnimateWidget(true, false, null, "none");
        }

        private static IEasingFunction MakeEase(AnimSpec spec, bool isShow)
        {
            var mode = (isShow && spec.Mode == "In") ? EasingMode.EaseOut
                     : spec.Mode == "InOut" ? EasingMode.EaseInOut
                     : spec.Mode == "Out" ? EasingMode.EaseOut : EasingMode.EaseIn;
            switch (spec.Ease)
            {
                case "Sine": return new SineEase { EasingMode = mode };
                case "Quadratic": return new QuadraticEase { EasingMode = mode };
                case "Cubic": return new CubicEase { EasingMode = mode };
                case "Quartic": return new QuarticEase { EasingMode = mode };
                case "Quintic": return new QuinticEase { EasingMode = mode };
                case "Exponential": return new ExponentialEase { EasingMode = mode };
                case "Back": return new BackEase { EasingMode = mode, Amplitude = spec.Amp };
                default: return null;
            }
        }

        private void AnimateWidget(bool show, bool closeAfter, string animIdOverride, string pendingAction)
        {
            AnimSpec spec;
            string aid = animIdOverride ?? _cfg.HideAnim;
            if (!_anims.TryGetValue(aid, out spec)) spec = _anims["float"];

            _activeAnimSeq++;
            string myTag = "EwAnim_" + _activeAnimSeq;
            var dur = new Duration(TimeSpan.FromMilliseconds(spec.Ms));
            var ease = MakeEase(spec, show);

            if (show)
            {
                _pendingAnimAction = "none";
                _win.Visibility = Visibility.Visible;
                _win.IsHitTestVisible = true;
                if (_lastStatus == "Playing" && _eqTimer != null && !_eqTimer.IsEnabled) _eqTimer.Start();

                var op = new DoubleAnimation(_win.Opacity, 1, dur) { EasingFunction = ease, Name = myTag };
                var sx = new DoubleAnimation(_cardScale.ScaleX, 1, dur) { EasingFunction = ease };
                var sy = new DoubleAnimation(_cardScale.ScaleY, 1, dur) { EasingFunction = ease };
                var tx = new DoubleAnimation(_cardShift.X, 0, dur) { EasingFunction = ease };
                var ty = new DoubleAnimation(_cardShift.Y, 0, dur) { EasingFunction = ease };
                _win.BeginAnimation(UIElement.OpacityProperty, op);
                _cardScale.BeginAnimation(ScaleTransform.ScaleXProperty, sx);
                _cardScale.BeginAnimation(ScaleTransform.ScaleYProperty, sy);
                _cardShift.BeginAnimation(TranslateTransform.XProperty, tx);
                _cardShift.BeginAnimation(TranslateTransform.YProperty, ty);
            }
            else
            {
                _win.IsHitTestVisible = false;
                _volPopup.IsOpen = false;
                var op = new DoubleAnimation(_win.Opacity, 0, dur) { EasingFunction = ease, Name = myTag };
                var sx = new DoubleAnimation(_cardScale.ScaleX, spec.Scale, dur) { EasingFunction = ease };
                var sy = new DoubleAnimation(_cardScale.ScaleY, spec.Scale, dur) { EasingFunction = ease };
                var tx = new DoubleAnimation(_cardShift.X, spec.DX, dur) { EasingFunction = ease };
                var ty = new DoubleAnimation(_cardShift.Y, spec.DY, dur) { EasingFunction = ease };

                _pendingAnimAction = closeAfter ? "close" : (pendingAction == "preview_show" ? "preview_show" : "hide");
                _pendingPreviewId = aid;
                op.Completed += (s, e) =>
                {
                    var clk = s as AnimationClock;
                    if (clk != null && clk.Timeline != null && clk.Timeline.Name != "EwAnim_" + _activeAnimSeq) return;
                    string act = _pendingAnimAction;
                    _pendingAnimAction = "none";
                    if (act == "close") { try { _tabWin.Close(); } catch { } _win.Close(); }
                    else if (act == "preview_show") AnimateWidget(true, false, _pendingPreviewId, "none");
                    else if (act == "hide" && _isHiddenByAuto) { _win.Visibility = Visibility.Hidden; ShowBookmarkTab(); }
                };
                _win.BeginAnimation(UIElement.OpacityProperty, op);
                _cardScale.BeginAnimation(ScaleTransform.ScaleXProperty, sx);
                _cardScale.BeginAnimation(ScaleTransform.ScaleYProperty, sy);
                _cardShift.BeginAnimation(TranslateTransform.XProperty, tx);
                _cardShift.BeginAnimation(TranslateTransform.YProperty, ty);
            }
        }

        private void RequestManualHide()
        {
            if (_isAnimatingClose || _isHiddenByAuto) return;
            _manualHide = true;
            _manualPeekHwnd = 0;
            _isHiddenByAuto = true;
            AnimateWidget(false, false, null, "hide");
        }

        private void RequestSmoothClose()
        {
            if (_isAnimatingClose) return;
            _isAnimatingClose = true;
            HideBookmarkTab();
            AnimateWidget(false, true, null, "close");
        }

        private void CheckAutoHide()
        {
            if (_isAnimatingClose || _modalOpen || _manualHide) return;
            if (!_cfg.AutoHide)
            {
                _manualPeekHwnd = 0;
                if (_isHiddenByAuto) { _isHiddenByAuto = false; HideBookmarkTab(); AnimateWidget(true, false, null, "none"); }
                return;
            }
            if (_volPopup.IsOpen) return;
            if (NativeAudio.GetForegroundPid() == _selfPid) return;
            long fgHwnd = NativeAudio.GetForegroundHwnd();
            string cls = NativeAudio.GetForegroundClass();
            if (_shellClasses.Contains(cls))
            {
                _manualPeekHwnd = 0;
                if (_isHiddenByAuto) { _isHiddenByAuto = false; HideBookmarkTab(); AnimateWidget(true, false, null, "none"); }
                return;
            }
            if (_manualPeekHwnd != 0 && fgHwnd == _manualPeekHwnd) return;
            _manualPeekHwnd = 0;
            if (!_isHiddenByAuto) { _isHiddenByAuto = true; AnimateWidget(false, false, null, "hide"); }
        }

        private void UpdateMarquee(bool force)
        {
            string title = _songTxt.Text ?? "";
            if (!force && title == _lastMarqueeTitle) return;
            _lastMarqueeTitle = title;
            _songShift.BeginAnimation(TranslateTransform.XProperty, null);
            _songShift.X = 0;

            _win.Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                _songTxt.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double textW = _songTxt.DesiredSize.Width;
                double viewW = _songHost.ActualWidth > 0 ? _songHost.ActualWidth : 320;
                double overflow = textW - viewW;
                if (overflow <= 4) return;
                double dist = -(overflow + 10);
                double travel = Math.Max(2.5, Math.Min(12.0, overflow / 32.0));
                const double pause = 1.6;
                double total = pause + travel + pause;

                var anim = new DoubleAnimationUsingKeyFrames { Duration = new Duration(TimeSpan.FromSeconds(total)), RepeatBehavior = RepeatBehavior.Forever, AutoReverse = true };
                anim.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
                anim.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(pause))));
                anim.KeyFrames.Add(new LinearDoubleKeyFrame(dist, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(pause + travel))));
                anim.KeyFrames.Add(new LinearDoubleKeyFrame(dist, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(total))));
                _songShift.BeginAnimation(TranslateTransform.XProperty, anim);
            }));
        }

        private void StepEqualizer()
        {
            bool active = _lastStatus == "Playing" && !_isHiddenByAuto;
            _eqTick++;
            if (active && _eqTick % 2 == 0)
                for (int i = 0; i < 4; i++) _eqTargets[i] = _rng.Next(4, 14);
            else if (!active)
                for (int i = 0; i < 4; i++) _eqTargets[i] = 3;

            bool allRest = true;
            for (int i = 0; i < 4; i++)
            {
                double next = _eqHeights[i] + (_eqTargets[i] - _eqHeights[i]) * 0.42;
                if (Math.Abs(next - 3.0) > 0.25) allRest = false;
                _eqHeights[i] = next;
                if (Math.Abs(_eqBars[i].Height - next) > 0.15) _eqBars[i].Height = next;
            }
            if (!active && allRest && _eqTimer != null)
            {
                for (int i = 0; i < 4; i++) { _eqHeights[i] = 3; _eqBars[i].Height = 3; }
                _eqTimer.Stop();
            }
        }

        private static string GetVolGlyph(int pct, bool muted)
        {
            if (muted) return "\uE74F";
            if (pct <= 0) return "\uE992";
            if (pct <= 33) return "\uE993";
            if (pct <= 66) return "\uE994";
            return "\uE995";
        }

        private void FlashVolBadge(string text)
        {
            _volBadgeTxt.Text = text;
            _volBadge.BeginAnimation(UIElement.OpacityProperty, null);
            _volBadge.Opacity = 1;
            var fade = new DoubleAnimation(1, 0, new Duration(TimeSpan.FromMilliseconds(350))) { BeginTime = TimeSpan.FromMilliseconds(1100) };
            _volBadge.BeginAnimation(UIElement.OpacityProperty, fade);
        }

        private void SyncVolumeUI(bool force)
        {
            float v = NativeAudio.GetVolume();
            if (v < 0) return;
            int pct = (int)Math.Round(v * 100);
            bool muted = NativeAudio.GetMute();
            if (!force && pct == _lastVolPct && muted == _lastVolMuted) return;
            _lastVolPct = pct; _lastVolMuted = muted;

            string glyph = GetVolGlyph(pct, muted);
            _volBtn.Content = glyph;
            _muteBtn.Content = glyph;
            string muteTip = T(muted ? "unmute" : "mute");
            _muteBtn.ToolTip = muteTip;
            _volPct.Text = muted ? "×" : pct + "%";
            _volBtn.ToolTip = T("volume") + " — " + (muted ? muteTip : pct + "%");
            _volUpdating = true;
            _volSlider.Value = pct;
            _volUpdating = false;
        }

        private void SetVolumePercent(int pct, bool showBadge)
        {
            pct = Math.Max(0, Math.Min(100, pct));
            NativeAudio.SetVolume(pct / 100f);
            if (pct > 0 && NativeAudio.GetMute()) NativeAudio.SetMute(false);
            SyncVolumeUI(false);
            if (showBadge) FlashVolBadge(pct + "%");
        }

        private void ToggleMute(bool showBadge)
        {
            bool m = !NativeAudio.GetMute();
            NativeAudio.SetMute(m);
            SyncVolumeUI(false);
            if (showBadge) FlashVolBadge(m ? "×" : (int)Math.Round(NativeAudio.GetVolume() * 100) + "%");
        }

        private static string FormatTime(double sec)
        {
            int s = Math.Max(0, (int)Math.Floor(sec));
            var ts = TimeSpan.FromSeconds(s);
            return ts.TotalHours >= 1
                ? string.Format("{0}:{1:D2}:{2:D2}", (int)Math.Floor(ts.TotalHours), ts.Minutes, ts.Seconds)
                : string.Format("{0}:{1:D2}", ts.Minutes, ts.Seconds);
        }

        private void CommitSeek()
        {
            if (!_isSeeking) return;
            _isSeeking = false;
            _seekIgnoreUntil = DateTime.UtcNow.AddMilliseconds(1200);
            var s = GetSession();
            if (s != null && _trackEndSec > 0)
            {
                double rel = Math.Max(0, Math.Min(_trackEndSec, _seek.Value));
                long ticks = (long)(_trackStartTicks + rel * 10000000.0);
                if (ticks < 500000) ticks = 500000;
                try { var _ = s.TryChangePlaybackPositionAsync(ticks); } catch { }
                _timeCur.Text = FormatTime(rel);
                _lastPosSec = _trackStartSec + rel;
            }
        }

        private void ClearArt()
        {
            _curArtRaw = null; _artBrushColor = null; _artBrushGray = null;
            if (_art.Background != null) _art.Background = null;
        }

        private void RenderArt(bool? overrideGray = null)
        {
            if (_curArtRaw == null) { if (_art.Background != null) _art.Background = null; return; }
            bool useGray = overrideGray.HasValue ? overrideGray.Value : _cfg.BwArt;
            if (useGray)
            {
                if (_artBrushGray == null)
                {
                    var gray = new FormatConvertedBitmap(_curArtRaw, PixelFormats.Gray8, null, 0);
                    gray.Freeze();
                    var b = new ImageBrush(gray) { Stretch = Stretch.UniformToFill };
                    b.Freeze();
                    _artBrushGray = b;
                }
                if (!ReferenceEquals(_art.Background, _artBrushGray)) _art.Background = _artBrushGray;
            }
            else
            {
                if (_artBrushColor == null)
                {
                    var b = new ImageBrush(_curArtRaw) { Stretch = Stretch.UniformToFill };
                    b.Freeze();
                    _artBrushColor = b;
                }
                if (!ReferenceEquals(_art.Background, _artBrushColor)) _art.Background = _artBrushColor;
            }
        }

        private void SetArt(GlobalSystemMediaTransportControlsSessionMediaProperties p)
        {
            if (p == null || p.Thumbnail == null) { ClearArt(); return; }
            try
            {
                using (var ras = AwaitWinRt(p.Thumbnail.OpenReadAsync(), 2500))
                {
                    if (ras == null) { ClearArt(); return; }
                    ulong size = ras.Size;
                    if (size == 0 || size > 16UL * 1024UL * 1024UL) { ClearArt(); return; }
                    byte[] bytes;
                    using (var input = ras.GetInputStreamAt(0))
                    using (var dr = new Windows.Storage.Streams.DataReader(input))
                    {
                        uint loaded = AwaitWinRt(dr.LoadAsync((uint)size), 2500);
                        if (loaded == 0) { ClearArt(); return; }
                        bytes = new byte[loaded];
                        dr.ReadBytes(bytes);
                    }
                    using (var mem = new MemoryStream(bytes, false))
                    {
                        var img = new BitmapImage();
                        img.BeginInit();
                        img.CacheOption = BitmapCacheOption.OnLoad;
                        img.DecodePixelWidth = 220;
                        img.StreamSource = mem;
                        img.EndInit();
                        img.Freeze();
                        _curArtRaw = img;
                        _artBrushColor = null; _artBrushGray = null;
                        RenderArt();
                    }
                }
            }
            catch { ClearArt(); }
        }

        private bool IsLiked(string title, string artist)
        {
            if (string.IsNullOrWhiteSpace(title)) return false;
            string k = MakeKey(title, artist);
            for (int i = 0; i < _likes.Count; i++) if (_likes[i].Key == k) return true;
            return false;
        }

        private void SetLikeUI()
        {
            if (string.IsNullOrWhiteSpace(_curTitle))
            {
                _likeBtn.IsEnabled = false; _likeBtn.Tag = "Off"; _likeBtn.Content = "\uEB51"; _likeBtn.ToolTip = T("likeOff");
                return;
            }
            _likeBtn.IsEnabled = true;
            bool liked = IsLiked(_curTitle, _curArtist);
            _likeBtn.Tag = liked ? "On" : "Off";
            _likeBtn.Content = liked ? "\uEB52" : "\uEB51";
            _likeBtn.ToolTip = T(liked ? "likeOn" : "likeOff");
        }

        private void ToggleLike()
        {
            if (string.IsNullOrWhiteSpace(_curTitle)) return;
            string k = MakeKey(_curTitle, _curArtist);
            int idx = _likes.FindIndex(x => x.Key == k);
            if (idx >= 0) _likes.RemoveAt(idx);
            else _likes.Insert(0, new LikeItem { Key = k, Title = _curTitle, Artist = _curArtist, App = _curApp, LikedAt = DateTime.Now.ToString("yyyy-MM-dd HH:mm") });
            SaveLikes();
            SetLikeUI();
        }

        private void RecordHistory(string title, string artist, string app)
        {
            if (string.IsNullOrWhiteSpace(title)) return;
            string k = MakeKey(title, artist);
            if (_history.Count > 0 && _history[0].Key == k) return;
            _history.Insert(0, new HistoryItem { Id = Guid.NewGuid().ToString("N"), Key = k, Title = title, Artist = artist, App = app, PlayedAt = DateTime.Now.ToString("dd.MM HH:mm") });
            while (_history.Count > HistoryMax) _history.RemoveAt(_history.Count - 1);
            SaveHistory();
        }

        private void SetRepeatUI()
        {
            _repeatBtn.Tag = _repeatTrack ? "On" : "Off";
            _repeatBtn.Content = _repeatTrack ? "\uE8ED" : "\uE8EE";
            _repeatBtn.ToolTip = T(_repeatTrack ? "repeatOn" : "repeatOff");
        }

        private void SetShuffleUI()
        {
            _shuffleBtn.Tag = _shuffleOn ? "On" : "Off";
            _shuffleBtn.ToolTip = T(_shuffleOn ? "shuffleOn" : "shuffleOff");
        }

        private void UpdateTimerInterval(double remSec = 999.0)
        {
            if (_timer == null) return;
            bool needFastRepeat = !string.IsNullOrEmpty(_lastStatus) && _repeatTrack && !_repeatNative;
            int ms = (needFastRepeat && _lastStatus == "Playing" && remSec <= 15.0) ? 200
                   : (_isHiddenByAuto && !needFastRepeat) ? 1500
                   : (_lastStatus == "Playing" || needFastRepeat) ? 500 : 1200;
            if ((int)_timer.Interval.TotalMilliseconds != ms)
                _timer.Interval = TimeSpan.FromMilliseconds(ms);
        }

        private void StartShuffleJump(int steps)
        {
            if (steps <= 0 || _repeatTrack) return;
            _shuffleStepsLeft = steps;
            _shuffleInProgress = true;
            _lastSkipAt = DateTime.UtcNow;
            _lastShuffleActionAt = DateTime.UtcNow;
            if (!_shuffleSkipTimer.IsEnabled) _shuffleSkipTimer.Start();
        }

        private void OnShuffleSkipTick(object sender, EventArgs e)
        {
            if (_shuffleStepsLeft <= 0 || _repeatTrack)
            {
                _shuffleSkipTimer.Stop(); _shuffleStepsLeft = 0; _shuffleInProgress = false;
                _forcePropsRefresh = true; _quickTimer.Stop(); _quickTimer.Start();
                return;
            }
            var s = _cachedSession ?? GetSession();
            if (s == null) { _shuffleSkipTimer.Stop(); _shuffleStepsLeft = 0; _shuffleInProgress = false; return; }
            _shuffleStepsLeft--;
            _lastSkipAt = DateTime.UtcNow;
            _lastShuffleActionAt = DateTime.UtcNow;
            try { var _ = s.TrySkipNextAsync(); } catch { _cachedSession = null; }
            if (_shuffleStepsLeft <= 0)
            {
                _shuffleSkipTimer.Stop(); _shuffleInProgress = false;
                _forcePropsRefresh = true; _quickTimer.Stop(); _quickTimer.Start();
            }
        }

        private void ToggleShuffle()
        {
            _shuffleOn = !_shuffleOn;
            _shuffleSetAt = DateTime.UtcNow;
            _shuffleNative = false;
            _shuffleStepsLeft = 0; _shuffleInProgress = false;
            if (_shuffleSkipTimer.IsEnabled) _shuffleSkipTimer.Stop();
            var s = GetSession();
            if (s != null)
            {
                try
                {
                    var pb = s.GetPlaybackInfo();
                    if (pb != null && pb.Controls != null && pb.Controls.IsShuffleEnabled)
                        _shuffleNative = AwaitWinRt(s.TryChangeShuffleActiveAsync(_shuffleOn), 1500);
                }
                catch { _shuffleNative = false; }
            }
            SetShuffleUI();
        }

        private void ToggleRepeat()
        {
            _repeatTrack = !_repeatTrack;
            _repeatSetAt = DateTime.UtcNow;
            _lastActionAt = DateTime.MinValue;
            _autoBackTries = 0;
            _repeatNative = false;
            _repeatLoopCount = 0;
            if (_repeatTrack)
            {
                _shuffleStepsLeft = 0; _shuffleInProgress = false;
                if (_shuffleSkipTimer.IsEnabled) _shuffleSkipTimer.Stop();
            }
            var s = GetSession();
            if (s != null)
            {
                try
                {
                    var pb = s.GetPlaybackInfo();
                    if (_repeatTrack)
                    {
                        _repeatApp = s.SourceAppUserModelId ?? "";
                        _repeatKey = _trackKey;
                        if (string.IsNullOrEmpty(_repeatKey))
                        {
                            var p = AwaitWinRt(s.TryGetMediaPropertiesAsync(), 1500);
                            if (p != null) _repeatKey = _repeatApp + "|" + p.Title + "|" + p.Artist;
                        }
                        if (pb != null && pb.Controls != null && pb.Controls.IsRepeatEnabled)
                            _repeatNative = AwaitWinRt(s.TryChangeAutoRepeatModeAsync(MediaPlaybackAutoRepeatMode.Track), 1500);
                    }
                    else
                    {
                        if (pb != null && ((pb.AutoRepeatMode.HasValue && pb.AutoRepeatMode.Value == MediaPlaybackAutoRepeatMode.Track) || (pb.Controls != null && pb.Controls.IsRepeatEnabled)))
                            AwaitWinRt(s.TryChangeAutoRepeatModeAsync(MediaPlaybackAutoRepeatMode.None), 1500);
                        _repeatKey = ""; _repeatApp = "";
                    }
                }
                catch { }
            }
            else if (!_repeatTrack) { _repeatKey = ""; _repeatApp = ""; }
            SetRepeatUI();
            UpdateTimerInterval();
        }

        private void OnPrevClick()
        {
            var s = _cachedSession ?? GetSession();
            if (s == null) return;
            _pinnedSessionId = s.SourceAppUserModelId ?? "";
            _lastSkipAt = DateTime.UtcNow; _forcePropsRefresh = true;
            try { var _ = s.TrySkipPreviousAsync(); } catch { _cachedSession = null; }
            _quickTimer.Stop(); _quickTimer.Start();
        }

        private void OnNextClick()
        {
            var s = _cachedSession ?? GetSession();
            if (s == null) return;
            _pinnedSessionId = s.SourceAppUserModelId ?? "";
            _lastSkipAt = DateTime.UtcNow; _forcePropsRefresh = true;
            if (_shuffleOn && !_shuffleNative && !_repeatTrack)
                StartShuffleJump(_rng.Next(2, 7));
            else
            {
                try { var _ = s.TrySkipNextAsync(); } catch { _cachedSession = null; }
                _quickTimer.Stop(); _quickTimer.Start();
            }
        }

        private void OnPlayPauseClick(Button extraBtn = null)
        {
            var s = _cachedSession ?? GetSession();
            if (s == null) return;
            string sid = s.SourceAppUserModelId ?? "";
            _pinnedSessionId = sid;
            bool nextPlaying = _lastStatus != "Playing";
            if (nextPlaying) { _pausedKeepPinned = false; _bgPlayingAtPause.Clear(); }
            else { _pausedKeepPinned = true; CaptureBgPlaying(sid); }

            _lastStatus = nextPlaying ? "Playing" : "Paused";
            _playToggledAt = DateTime.UtcNow;
            string glyph = nextPlaying ? "\uE769" : "\uE768";
            _playBtn.Content = glyph;
            if (extraBtn != null) extraBtn.Content = glyph;
            if (nextPlaying && _eqTimer != null && !_eqTimer.IsEnabled) _eqTimer.Start();
            UpdateTimerInterval();
            try { var _ = s.TryTogglePlayPauseAsync(); } catch { _cachedSession = null; }
            _quickTimer.Stop(); _quickTimer.Start();
        }

        private void CaptureBgPlaying(string excludeId)
        {
            _bgPlayingAtPause.Clear();
            if (_mgr == null) return;
            try
            {
                foreach (var s in _mgr.GetSessions())
                {
                    string sid = s.SourceAppUserModelId ?? "";
                    if (sid == excludeId) continue;
                    try { if (s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing) _bgPlayingAtPause.Add(sid); } catch { }
                }
            }
            catch { }
        }

        private GlobalSystemMediaTransportControlsSession GetSession()
        {
            if (_mgr == null) return null;
            GlobalSystemMediaTransportControlsSession cur = null;
            try { cur = _mgr.GetCurrentSession(); } catch { }
            IReadOnlyList<GlobalSystemMediaTransportControlsSession> all = null;
            try { all = _mgr.GetSessions(); } catch { }
            if (all == null || all.Count == 0)
            {
                _pinnedSessionId = ""; _pausedKeepPinned = false;
                return cur;
            }

            GlobalSystemMediaTransportControlsSession pinned = null, firstPlaying = null, newPlaying = null;
            bool curPlaying = false;
            string curId = cur != null ? (cur.SourceAppUserModelId ?? "") : "";

            foreach (var s in all)
            {
                string sid = s.SourceAppUserModelId ?? "";
                if (!string.IsNullOrEmpty(_pinnedSessionId) && sid == _pinnedSessionId) pinned = s;
                bool isPl = false;
                try { isPl = s.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing; } catch { }
                if (isPl)
                {
                    if (firstPlaying == null) firstPlaying = s;
                    if (sid == curId) curPlaying = true;
                    if (!_bgPlayingAtPause.Contains(sid) && sid != _pinnedSessionId && newPlaying == null) newPlaying = s;
                }
            }

            if (_pausedKeepPinned && pinned != null)
            {
                if (newPlaying != null)
                {
                    _pausedKeepPinned = false; _bgPlayingAtPause.Clear();
                    _pinnedSessionId = newPlaying.SourceAppUserModelId ?? "";
                    return newPlaying;
                }
                return pinned;
            }
            _pausedKeepPinned = false; _bgPlayingAtPause.Clear();

            if (curPlaying && cur != null) { _pinnedSessionId = curId; return cur; }
            if (pinned != null)
            {
                try { if (pinned.GetPlaybackInfo().PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing) return pinned; } catch { }
            }
            if (firstPlaying != null) { _pinnedSessionId = firstPlaying.SourceAppUserModelId ?? ""; return firstPlaying; }
            if (pinned != null) return pinned;
            if (cur != null) { _pinnedSessionId = curId; return cur; }
            _pinnedSessionId = all[0].SourceAppUserModelId ?? "";
            return all[0];
        }

        private void Refresh()
        {
            try
            {
                if (!_isHiddenByAuto) SyncVolumeUI(false);
                var s = GetSession();
                _cachedSession = s;
                if (s == null)
                {
                    if (!string.IsNullOrEmpty(_trackKey) || !string.IsNullOrEmpty(_lastStatus))
                    {
                        ClearArt();
                        _trackKey = ""; _cachedProps = null; _cachedSession = null; _lastSrc = "";
                        _playToggledAt = DateTime.MinValue;
                        _curTitle = ""; _curArtist = ""; _curApp = "";
                        _appTxt.Text = T("none"); _songTxt.Text = T("silent"); _artistTxt.Text = T("turnOn");
                        UpdateMarquee(false);
                        _playBtn.Content = "\uE768";
                        _seek.IsEnabled = false; _seek.Maximum = 100; _seek.Value = 0;
                        _timeCur.Text = "0:00"; _timeTot.Text = "0:00";
                        _trackStartTicks = 0; _trackStartSec = 0; _trackEndSec = 0;
                        _lastTrackKey = ""; _lastEndSec = 0; _lastPosSec = 0; _lastStatus = "";
                        SetLikeUI();
                    }
                    UpdateTimerInterval();
                    return;
                }

                var now = DateTime.UtcNow;
                string src = s.SourceAppUserModelId ?? "";
                var pb = s.GetPlaybackInfo();
                string status = pb != null ? pb.PlaybackStatus.ToString() : "Paused";
                bool playing = status == "Playing";

                double startSec = 0, endSec = 0, posSec = 0;
                long startTicks = 0;
                try
                {
                    var tl = s.GetTimelineProperties();
                    if (tl != null)
                    {
                        startTicks = tl.StartTime.Ticks;
                        startSec = tl.StartTime.TotalSeconds;
                        endSec = tl.EndTime.TotalSeconds;
                        posSec = tl.Position.TotalSeconds;
                        if (playing && tl.LastUpdatedTime.Year > 2000)
                        {
                            double el = (DateTimeOffset.UtcNow - tl.LastUpdatedTime).TotalSeconds;
                            if (el > 0 && el < 3600) posSec += el;
                        }
                        if (endSec > 0 && posSec > endSec) posSec = endSec;
                    }
                }
                catch { }

                bool needProps = _forcePropsRefresh || _cachedProps == null || src != _lastSrc ||
                                 Math.Abs(endSec - _lastEndSec) > 0.5 || (now - _lastPropsAt).TotalSeconds >= 2.2;
                if (needProps)
                {
                    _cachedProps = AwaitWinRt(s.TryGetMediaPropertiesAsync(), 2000);
                    _lastPropsAt = now; _forcePropsRefresh = false; _lastSrc = src;
                }
                var p = _cachedProps;
                if (p == null) return;

                string[] parts = src.Split('!');
                string appName = parts[parts.Length - 1];
                if (appName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) appName = appName.Substring(0, appName.Length - 4);
                string appLabel = T("playing") + appName;
                if (_appTxt.Text != appLabel) _appTxt.Text = appLabel;
                string titleStr = p.Title ?? "", artistStr = p.Artist ?? "";
                if (_songTxt.Text != titleStr) _songTxt.Text = titleStr;
                if (_artistTxt.Text != artistStr) _artistTxt.Text = artistStr;
                _curTitle = titleStr; _curArtist = artistStr; _curApp = appName;
                string key = src + "|" + titleStr + "|" + artistStr;
                if (titleStr != _lastMarqueeTitle) UpdateMarquee(false);

                bool inPlayGrace = (now - _playToggledAt).TotalSeconds < 1.0;
                if (inPlayGrace && status == _lastStatus) { _playToggledAt = DateTime.MinValue; inPlayGrace = false; }
                if (!inPlayGrace)
                {
                    string pg = playing ? "\uE769" : "\uE768";
                    if ((string)_playBtn.Content != pg) _playBtn.Content = pg;
                }
                else { playing = _lastStatus == "Playing"; status = _lastStatus; }

                if (playing && !_isHiddenByAuto && !_eqTimer.IsEnabled) _eqTimer.Start();

                if (key != _trackKey)
                {
                    bool prevNearEnd = _lastEndSec > 3 && (_lastEndSec - _lastPosSec) <= 12.0;
                    string oldTrack = _trackKey;
                    _trackKey = key; _artTries = 0;
                    ClearArt(); SetLikeUI();
                    if (playing && !string.IsNullOrEmpty(_curTitle)) RecordHistory(_curTitle, _curArtist, _curApp);
                    if (_shuffleOn && !_shuffleNative && !_repeatTrack && !_shuffleInProgress &&
                        !string.IsNullOrEmpty(oldTrack) && prevNearEnd &&
                        (now - _lastSkipAt).TotalSeconds > 3.0 && (now - _lastShuffleActionAt).TotalSeconds > 4.0)
                        StartShuffleJump(_rng.Next(1, 5));
                    if (!_shuffleInProgress && !string.IsNullOrEmpty(titleStr) && !_shuffleRecent.Contains(key))
                    {
                        _shuffleRecent.Insert(0, key);
                        while (_shuffleRecent.Count > 8) _shuffleRecent.RemoveAt(_shuffleRecent.Count - 1);
                    }
                }
                else if (playing && !string.IsNullOrEmpty(_curTitle) && _lastStatus != "Playing")
                    RecordHistory(_curTitle, _curArtist, _curApp);

                if (_curArtRaw == null && _artTries < 4) { _artTries++; SetArt(p); }

                if (pb != null && pb.Controls != null && pb.Controls.IsShuffleEnabled && (now - _shuffleSetAt).TotalSeconds > 1.8 && pb.IsShuffleActive.HasValue)
                {
                    _shuffleNative = true;
                    if (pb.IsShuffleActive.Value != _shuffleOn) { _shuffleOn = pb.IsShuffleActive.Value; SetShuffleUI(); }
                }

                string am = pb != null && pb.AutoRepeatMode.HasValue ? pb.AutoRepeatMode.Value.ToString() : "";
                if ((now - _repeatSetAt).TotalSeconds > 1.8)
                {
                    if (am == "Track" && !_repeatTrack) { _repeatTrack = true; _repeatNative = true; _repeatApp = src; _repeatKey = key; SetRepeatUI(); UpdateTimerInterval(); }
                    else if (_repeatNative && (am == "None" || am == "List")) { _repeatTrack = false; _repeatNative = false; _repeatKey = ""; _repeatApp = ""; SetRepeatUI(); UpdateTimerInterval(); }
                    else if (_repeatTrack && !_repeatNative && am == "Track") { _repeatNative = true; UpdateTimerInterval(); }
                }

                double durSec = Math.Max(0, endSec - startSec);
                if (durSec > 0)
                {
                    _trackStartTicks = startTicks; _trackStartSec = startSec; _trackEndSec = durSec;
                    if (!_seek.IsEnabled) _seek.IsEnabled = true;
                    if (_seek.Maximum != durSec) _seek.Maximum = durSec;
                    if (!_isHiddenByAuto && !_isSeeking && now > _seekIgnoreUntil)
                    {
                        double rel = Math.Max(0, Math.Min(durSec, posSec - startSec));
                        _seek.Value = rel;
                        string ct = FormatTime(rel);
                        if (_timeCur.Text != ct) _timeCur.Text = ct;
                    }
                    string tt = FormatTime(durSec);
                    if (_timeTot.Text != tt) _timeTot.Text = tt;
                }
                else
                {
                    _trackStartTicks = 0; _trackStartSec = 0; _trackEndSec = 0;
                    if (_seek.IsEnabled) _seek.IsEnabled = false;
                    if (!_isSeeking) { _seek.Maximum = 100; _seek.Value = 0; if (_timeCur.Text != "0:00") _timeCur.Text = "0:00"; }
                    if (_timeTot.Text != "0:00") _timeTot.Text = "0:00";
                }

                double curRemSec = endSec > 3 ? (endSec - posSec) : 999.0;
                if (_repeatTrack && !_repeatNative && !_isSeeking && now > _seekIgnoreUntil)
                {
                    bool recentSkip = (now - _lastSkipAt).TotalSeconds < 5.0;
                    bool seekOk = (now - _lastActionAt).TotalSeconds > 1.4;
                    bool prevOk = (now - _lastActionAt).TotalSeconds > 0.9;

                    if (src != _repeatApp || string.IsNullOrEmpty(_repeatKey) || recentSkip)
                    {
                        _repeatApp = src; _repeatKey = key; _autoBackTries = 0;
                    }
                    else if (key == _repeatKey)
                    {
                        _autoBackTries = 0;
                        if (endSec > 3 && seekOk)
                        {
                            double rem = endSec - posSec;
                            bool endedStop = !playing && (_lastStatus == "Playing" || status == "Stopped") && rem <= 4.0;
                            bool nearEnd = playing && rem <= 2.2;
                            if (nearEnd || endedStop)
                            {
                                _lastActionAt = now;
                                bool seeked = false;
                                try
                                {
                                    // +0.05s (+0.10s on retry) because Electron/Chromium players ignore exact 0 ticks
                                    long offset = (_repeatLoopCount > 0 && _lastPosSec > endSec - 3.0) ? 1000000L : 500000L;
                                    seeked = AwaitWinRt(s.TryChangePlaybackPositionAsync(startTicks + offset), 1500);
                                    if (!playing) { var _ = s.TryPlayAsync(); }
                                }
                                catch { }
                                if (seeked)
                                {
                                    _repeatLoopCount++;
                                    posSec = startSec + 0.05;
                                    curRemSec = endSec - posSec;
                                    _lastPosSec = posSec;
                                    _seekIgnoreUntil = now.AddMilliseconds(900);
                                    if (!_isHiddenByAuto) { _seek.Value = 0; if (_timeCur.Text != "0:00") _timeCur.Text = "0:00"; }
                                }
                            }
                        }
                    }
                    else
                    {
                        bool wasNearEnd = _lastEndSec > 3 && (_lastEndSec - _lastPosSec) <= 12.0;
                        if (wasNearEnd && prevOk && _autoBackTries < 4)
                        {
                            _lastActionAt = now; _autoBackTries++; _forcePropsRefresh = true;
                            try { var _ = s.TrySkipPreviousAsync(); } catch { }
                        }
                        else if (!wasNearEnd) { _repeatKey = key; _autoBackTries = 0; }
                    }
                }

                _lastTrackKey = key;
                _lastEndSec = endSec;
                if (!_isSeeking && now > _seekIgnoreUntil) _lastPosSec = posSec;
                _lastStatus = status;
                UpdateTimerInterval(curRemSec);
            }
            catch { }
        }

        private void SetLang()
        {
            _closeBtn.ToolTip = T("close");
            _hideBtn.ToolTip = T("hideBtn");
            _gearBtn.ToolTip = T("settings");
            _histBtn.ToolTip = T("histBtn");
            _tabBody.ToolTip = T("showWidget");
            SetShuffleUI(); SetRepeatUI(); SetLikeUI(); SyncVolumeUI(true);
        }

        private void BuildTrayIcon()
        {
            _tray = new Forms.NotifyIcon { Text = "Echo Widget v" + AppVersion };
            try { _tray.Icon = File.Exists(_exePath) ? Drawing.Icon.ExtractAssociatedIcon(_exePath) : Drawing.SystemIcons.Application; }
            catch { _tray.Icon = Drawing.SystemIcons.Application; }
            _tray.MouseClick += (s, e) =>
            {
                if (e.Button == Forms.MouseButtons.Left)
                {
                    CloseTrayMenu();
                    if (_isHiddenByAuto) RestoreFromBookmark(); else RequestManualHide();
                }
                else if (e.Button == Forms.MouseButtons.Right) ShowTrayMenu();
            };
            _tray.Visible = true;
        }

        private void CloseTrayMenu()
        {
            if (_trayMenuWin != null) { try { _trayMenuWin.Close(); } catch { } _trayMenuWin = null; }
        }

        private void ShowTrayMenu()
        {
            CloseTrayMenu();
            var cursor = Forms.Cursor.Position;
            var wa = Forms.Screen.FromPoint(cursor).WorkingArea;
            double dpiX, dpiY; GetDpi(out dpiX, out dpiY);

            const string tmx = @"
<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
        xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
        Width='264' SizeToContent='Height' WindowStyle='None' AllowsTransparency='True'
        Background='Transparent' ShowInTaskbar='False' ResizeMode='NoResize' Topmost='True'>
 <Window.Resources>
  <Style x:Key='MenuBtn' TargetType='Button'>
   <Setter Property='Background' Value='Transparent'/><Setter Property='Foreground' Value='{DynamicResource T_TextPrimary}'/>
   <Setter Property='Cursor' Value='Hand'/><Setter Property='HorizontalContentAlignment' Value='Stretch'/>
   <Setter Property='Padding' Value='10,7'/><Setter Property='FontSize' Value='12'/>
   <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
    <Border x:Name='b' Background='{TemplateBinding Background}' CornerRadius='8' Padding='{TemplateBinding Padding}'><ContentPresenter HorizontalAlignment='Stretch' VerticalAlignment='Center'/></Border>
    <ControlTemplate.Triggers>
     <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource T_HoverBg}'/></Trigger>
     <Trigger Property='IsPressed' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource T_PressBg}'/></Trigger>
    </ControlTemplate.Triggers>
   </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='TrayMiniPlay' TargetType='Button'>
   <Setter Property='Background' Value='{DynamicResource T_AccentBg}'/><Setter Property='Foreground' Value='{DynamicResource T_AccentFg}'/>
   <Setter Property='FontFamily' Value='Segoe MDL2 Assets'/><Setter Property='FontSize' Value='11'/>
   <Setter Property='Width' Value='28'/><Setter Property='Height' Value='28'/><Setter Property='Cursor' Value='Hand'/>
   <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
    <Border x:Name='b' Background='{TemplateBinding Background}' CornerRadius='14'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
    <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource T_AccentHover}'/></Trigger></ControlTemplate.Triggers>
   </ControlTemplate></Setter.Value></Setter>
  </Style>
 </Window.Resources>
 <Border x:Name='RootCard' Margin='10' CornerRadius='14' Background='{DynamicResource T_DlgBg}' BorderBrush='{DynamicResource T_Border}' BorderThickness='1' Padding='8' RenderTransformOrigin='0.5,1.0'>
  <Border.RenderTransform><TransformGroup><ScaleTransform x:Name='MenuScale' ScaleX='1' ScaleY='0.92'/><TranslateTransform x:Name='MenuShift' Y='16'/></TransformGroup></Border.RenderTransform>
  <Border.Effect><DropShadowEffect Color='#FF000000' BlurRadius='14' ShadowDepth='2' Opacity='0.6'/></Border.Effect>
  <StackPanel>
   <Border Background='{DynamicResource T_CtrlBg}' BorderBrush='{DynamicResource T_ArtBorder}' BorderThickness='1' CornerRadius='10' Padding='10,8' Margin='0,0,0,6'>
    <DockPanel>
     <Button x:Name='TmPlay' DockPanel.Dock='Right' Style='{StaticResource TrayMiniPlay}' Margin='8,0,0,0'/>
     <StackPanel VerticalAlignment='Center'>
      <TextBlock x:Name='TmTitle' FontSize='12' FontWeight='SemiBold' Foreground='{DynamicResource T_TextPrimary}' TextTrimming='CharacterEllipsis'/>
      <TextBlock x:Name='TmSub' FontSize='10.5' Foreground='{DynamicResource T_TextSecondary}' TextTrimming='CharacterEllipsis'/>
     </StackPanel>
    </DockPanel>
   </Border>
   <Button x:Name='TmToggle' Style='{StaticResource MenuBtn}'><DockPanel><TextBlock DockPanel.Dock='Left' Text='&#xE7B3;' FontFamily='Segoe MDL2 Assets' FontSize='12.5' Foreground='{DynamicResource T_TextSecondary}' Width='22' VerticalAlignment='Center'/><TextBlock x:Name='TmToggleTxt' Foreground='{DynamicResource T_TextPrimary}' VerticalAlignment='Center'/></DockPanel></Button>
   <Border Padding='10,6' Margin='0,2,0,2'><DockPanel><TextBlock x:Name='TmThemeLbl' DockPanel.Dock='Left' FontSize='11' Foreground='{DynamicResource T_TextSecondary}' VerticalAlignment='Center' Margin='0,0,8,0'/><StackPanel x:Name='TmSwatches' Orientation='Horizontal' HorizontalAlignment='Right' VerticalAlignment='Center'/></DockPanel></Border>
   <Button x:Name='TmLock' Style='{StaticResource MenuBtn}'><DockPanel><Border x:Name='TmLockDot' DockPanel.Dock='Right' Width='28' Height='16' CornerRadius='8' VerticalAlignment='Center'><Ellipse x:Name='TmLockKnob' Width='10' Height='10' Margin='3,0' VerticalAlignment='Center'/></Border><TextBlock DockPanel.Dock='Left' Text='&#xE718;' FontFamily='Segoe MDL2 Assets' FontSize='12' Foreground='{DynamicResource T_TextSecondary}' Width='22' VerticalAlignment='Center'/><TextBlock x:Name='TmLockTxt' Foreground='{DynamicResource T_TextPrimary}' VerticalAlignment='Center'/></DockPanel></Button>
   <Button x:Name='TmAutoHide' Style='{StaticResource MenuBtn}'><DockPanel><Border x:Name='TmAhDot' DockPanel.Dock='Right' Width='28' Height='16' CornerRadius='8' VerticalAlignment='Center'><Ellipse x:Name='TmAhKnob' Width='10' Height='10' Margin='3,0' VerticalAlignment='Center'/></Border><TextBlock DockPanel.Dock='Left' Text='&#xE921;' FontFamily='Segoe MDL2 Assets' FontSize='11' Foreground='{DynamicResource T_TextSecondary}' Width='22' VerticalAlignment='Center'/><TextBlock x:Name='TmAhTxt' Foreground='{DynamicResource T_TextPrimary}' VerticalAlignment='Center'/></DockPanel></Button>
   <Rectangle Height='1' Fill='{DynamicResource T_ArtBorder}' Margin='8,5'/>
   <Button x:Name='TmFavs' Style='{StaticResource MenuBtn}'><DockPanel><Border DockPanel.Dock='Right' Background='{DynamicResource T_CtrlBg}' CornerRadius='7' Padding='6,1' VerticalAlignment='Center'><TextBlock x:Name='TmFavCnt' FontSize='10' FontWeight='SemiBold' Foreground='{DynamicResource T_TextSecondary}'/></Border><TextBlock DockPanel.Dock='Left' Text='&#xEB52;' FontFamily='Segoe MDL2 Assets' FontSize='12' Foreground='{DynamicResource T_LikeActiveFg}' Width='22' VerticalAlignment='Center'/><TextBlock x:Name='TmFavTxt' Foreground='{DynamicResource T_TextPrimary}' VerticalAlignment='Center'/></DockPanel></Button>
   <Button x:Name='TmHist' Style='{StaticResource MenuBtn}'><DockPanel><Border DockPanel.Dock='Right' Background='{DynamicResource T_CtrlBg}' CornerRadius='7' Padding='6,1' VerticalAlignment='Center'><TextBlock x:Name='TmHistCnt' FontSize='10' FontWeight='SemiBold' Foreground='{DynamicResource T_TextSecondary}'/></Border><TextBlock DockPanel.Dock='Left' Text='&#xE81C;' FontFamily='Segoe MDL2 Assets' FontSize='12' Foreground='{DynamicResource T_TextSecondary}' Width='22' VerticalAlignment='Center'/><TextBlock x:Name='TmHistTxt' Foreground='{DynamicResource T_TextPrimary}' VerticalAlignment='Center'/></DockPanel></Button>
   <Button x:Name='TmSettings' Style='{StaticResource MenuBtn}'><DockPanel><TextBlock DockPanel.Dock='Left' Text='&#xE713;' FontFamily='Segoe MDL2 Assets' FontSize='12.5' Foreground='{DynamicResource T_TextSecondary}' Width='22' VerticalAlignment='Center'/><TextBlock x:Name='TmSetTxt' Foreground='{DynamicResource T_TextPrimary}' VerticalAlignment='Center'/></DockPanel></Button>
   <Rectangle Height='1' Fill='{DynamicResource T_ArtBorder}' Margin='8,5'/>
   <Button x:Name='TmExit' Style='{StaticResource MenuBtn}'><DockPanel><TextBlock DockPanel.Dock='Left' Text='&#xE8BB;' FontFamily='Segoe MDL2 Assets' FontSize='10.5' Foreground='{DynamicResource T_TextSecondary}' Width='22' VerticalAlignment='Center'/><TextBlock x:Name='TmExitTxt' Foreground='{DynamicResource T_TextPrimary}' VerticalAlignment='Center'/></DockPanel></Button>
  </StackPanel>
 </Border>
</Window>";

            var mw = LoadXaml(tmx);
            ApplyTheme(mw, _cfg.Theme);
            _trayMenuWin = mw;

            var tmPlay = (Button)mw.FindName("TmPlay");
            tmPlay.Content = _lastStatus == "Playing" ? "\uE769" : "\uE768";
            ((TextBlock)mw.FindName("TmTitle")).Text = !string.IsNullOrEmpty(_curTitle) ? _curTitle : "Echo Widget v" + AppVersion;
            ((TextBlock)mw.FindName("TmSub")).Text = !string.IsNullOrEmpty(_curArtist) ? _curArtist : (!string.IsNullOrEmpty(_curApp) ? _curApp : T("silent"));
            tmPlay.Click += (s, e) => OnPlayPauseClick(tmPlay);

            ((TextBlock)mw.FindName("TmToggleTxt")).Text = T(_isHiddenByAuto ? "trayShow" : "trayHide");
            ((TextBlock)mw.FindName("TmThemeLbl")).Text = T("theme");
            ((TextBlock)mw.FindName("TmLockTxt")).Text = T("lockShort");
            ((TextBlock)mw.FindName("TmAhTxt")).Text = T("autoHideShort");
            ((TextBlock)mw.FindName("TmFavTxt")).Text = T("favBtn");
            ((TextBlock)mw.FindName("TmFavCnt")).Text = _likes.Count.ToString();
            ((TextBlock)mw.FindName("TmHistTxt")).Text = T("histBtn");
            ((TextBlock)mw.FindName("TmHistCnt")).Text = _history.Count.ToString();
            ((TextBlock)mw.FindName("TmSetTxt")).Text = T("settings");
            ((TextBlock)mw.FindName("TmExitTxt")).Text = T("trayExit");

            var lockPill = (Border)mw.FindName("TmLockDot"); var lockKnob = (Ellipse)mw.FindName("TmLockKnob");
            var ahPill = (Border)mw.FindName("TmAhDot"); var ahKnob = (Ellipse)mw.FindName("TmAhKnob");
            Action<Border, Ellipse, bool> setPill = (pill, knob, on) =>
            {
                pill.SetResourceReference(Border.BackgroundProperty, on ? "T_AccentBg" : "T_TrackBg");
                knob.SetResourceReference(Shape.FillProperty, on ? "T_AccentFg" : "T_TextSecondary");
                knob.HorizontalAlignment = on ? HorizontalAlignment.Right : HorizontalAlignment.Left;
            };
            setPill(lockPill, lockKnob, _cfg.LockPos);
            setPill(ahPill, ahKnob, _cfg.AutoHide);

            var swHost = (StackPanel)mw.FindName("TmSwatches");
            var swPrev = new Dictionary<string, string> { { "mono", "#FF1A1A1D" }, { "light", "#FFF5F5F7" }, { "neon", "#FFA855F7" }, { "amber", "#FFF59E0B" }, { "ocean", "#FF38BDF8" } };
            var swMap = new Dictionary<string, Border>();
            bool en = _cfg.Lang == "en";
            foreach (string tid in _themeOrder)
            {
                string idCopy = tid;
                var o = new Border { Width = 22, Height = 22, CornerRadius = new CornerRadius(11), Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(2), Cursor = Cursors.Hand, ToolTip = en ? _themes[tid].NameEn : _themes[tid].NameRu };
                o.BorderThickness = new Thickness(_cfg.Theme == tid ? 2 : 1);
                o.SetResourceReference(Border.BorderBrushProperty, _cfg.Theme == tid ? "T_AccentBg" : "T_CtrlBorder");
                o.Child = new Border { CornerRadius = new CornerRadius(8), Background = NewBrush(swPrev[tid]), BorderBrush = NewBrush("#44FFFFFF"), BorderThickness = new Thickness(1) };
                o.MouseLeftButtonDown += (s, e) =>
                {
                    _cfg.Theme = idCopy; ApplyTheme(_win, idCopy); ApplyTheme(mw, idCopy); RenderArt(); SaveConfig();
                    foreach (var kv in swMap)
                    {
                        kv.Value.BorderThickness = new Thickness(kv.Key == idCopy ? 2 : 1);
                        kv.Value.SetResourceReference(Border.BorderBrushProperty, kv.Key == idCopy ? "T_AccentBg" : "T_CtrlBorder");
                    }
                    e.Handled = true;
                };
                swMap[tid] = o;
                swHost.Children.Add(o);
            }

            ((Button)mw.FindName("TmToggle")).Click += (s, e) => { CloseTrayMenu(); if (_isHiddenByAuto) RestoreFromBookmark(); else RequestManualHide(); };
            ((Button)mw.FindName("TmLock")).Click += (s, e) => { _cfg.LockPos = !_cfg.LockPos; SaveConfig(); setPill(lockPill, lockKnob, _cfg.LockPos); };
            ((Button)mw.FindName("TmAutoHide")).Click += (s, e) =>
            {
                _cfg.AutoHide = !_cfg.AutoHide; SaveConfig();
                if (_cfg.AutoHide && !_autoHideTimer.IsEnabled) _autoHideTimer.Start();
                else if (!_cfg.AutoHide && !_isHiddenByAuto && _autoHideTimer.IsEnabled) _autoHideTimer.Stop();
                setPill(ahPill, ahKnob, _cfg.AutoHide); CheckAutoHide();
            };
            ((Button)mw.FindName("TmFavs")).Click += (s, e) => { CloseTrayMenu(); ShowListDialog(false); };
            ((Button)mw.FindName("TmHist")).Click += (s, e) => { CloseTrayMenu(); ShowListDialog(true); };
            ((Button)mw.FindName("TmSettings")).Click += (s, e) => { CloseTrayMenu(); ShowSettings(); };
            ((Button)mw.FindName("TmExit")).Click += (s, e) => { CloseTrayMenu(); RequestSmoothClose(); };

            mw.KeyDown += (s, e) => { if (e.Key == Key.Escape) CloseTrayMenu(); };
            mw.Deactivated += (s, e) => CloseTrayMenu();

            mw.Opacity = 0; mw.Left = -10000; mw.Top = -10000;
            mw.Show(); mw.UpdateLayout();
            double mwW = mw.ActualWidth > 0 ? mw.ActualWidth : 264;
            double mwH = mw.ActualHeight > 0 ? mw.ActualHeight : 380;
            double waL = wa.Left / dpiX, waT = wa.Top / dpiY, waR = wa.Right / dpiX, waB = wa.Bottom / dpiY;
            mw.Left = Math.Max(waL + 4, Math.Min(waR - mwW - 4, cursor.X / dpiX - mwW / 2));
            mw.Top = Math.Max(waT + 4, Math.Min(waB - mwH - 4, cursor.Y / dpiY - mwH - 4));

            NativeAudio.SetForegroundWindow(new WindowInteropHelper(mw).Handle);
            mw.Activate();

            var dur = new Duration(TimeSpan.FromMilliseconds(180));
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            mw.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, dur) { EasingFunction = ease });
            ((ScaleTransform)mw.FindName("MenuScale")).BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.92, 1, dur) { EasingFunction = ease });
            ((TranslateTransform)mw.FindName("MenuShift")).BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(16, 0, dur) { EasingFunction = ease });
        }

        private void ShowListDialog(bool isHist)
        {
            const string lxml = @"
<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
        xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
        Width='390' Height='440' WindowStyle='None' AllowsTransparency='True'
        Background='Transparent' ResizeMode='NoResize' WindowStartupLocation='CenterScreen'
        Topmost='True' ShowInTaskbar='False'>
 <Window.Resources>
  <Style x:Key='SecBtn' TargetType='Button'>
   <Setter Property='Background' Value='{DynamicResource T_CtrlBg}'/><Setter Property='Foreground' Value='{DynamicResource T_TextPrimary}'/>
   <Setter Property='BorderBrush' Value='{DynamicResource T_CtrlBorder}'/><Setter Property='BorderThickness' Value='1'/>
   <Setter Property='FontSize' Value='12'/><Setter Property='Height' Value='30'/><Setter Property='Padding' Value='12,0'/><Setter Property='Cursor' Value='Hand'/>
   <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
    <Border x:Name='b' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='8' Padding='{TemplateBinding Padding}'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
    <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='{DynamicResource T_AccentBg}'/><Setter TargetName='b' Property='Background' Value='{DynamicResource T_HoverBg}'/></Trigger></ControlTemplate.Triggers>
   </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='DlgCloseBtn' TargetType='Button'>
   <Setter Property='Background' Value='Transparent'/><Setter Property='Foreground' Value='{DynamicResource T_TopBtnFg}'/>
   <Setter Property='FontFamily' Value='Segoe MDL2 Assets'/><Setter Property='FontSize' Value='10'/><Setter Property='Width' Value='24'/><Setter Property='Height' Value='24'/><Setter Property='Cursor' Value='Hand'/>
   <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
    <Border x:Name='b' Background='{TemplateBinding Background}' CornerRadius='6'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
    <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource T_HoverBg}'/><Setter Property='Foreground' Value='{DynamicResource T_TextPrimary}'/></Trigger></ControlTemplate.Triggers>
   </ControlTemplate></Setter.Value></Setter>
  </Style>
 </Window.Resources>
 <Border x:Name='RootCard' Margin='8' CornerRadius='14' Background='{DynamicResource T_DlgBg}' BorderBrush='{DynamicResource T_Border}' BorderThickness='1' Padding='18,14'>
  <Border.Effect><DropShadowEffect Color='#FF000000' BlurRadius='14' ShadowDepth='2' Opacity='0.6'/></Border.Effect>
  <DockPanel>
   <DockPanel DockPanel.Dock='Top' Margin='0,0,0,10'>
    <Button x:Name='DlgClose' DockPanel.Dock='Right' Style='{StaticResource DlgCloseBtn}' Content='&#xE8BB;'/>
    <TextBlock x:Name='DlgTitle' FontSize='15' FontWeight='SemiBold' Foreground='{DynamicResource T_TextPrimary}' VerticalAlignment='Center'/>
   </DockPanel>
   <Border DockPanel.Dock='Top' Background='{DynamicResource T_CtrlBg}' BorderBrush='{DynamicResource T_CtrlBorder}' BorderThickness='1' CornerRadius='8' Padding='8,5' Margin='0,0,0,10'>
    <DockPanel>
     <TextBlock DockPanel.Dock='Left' Text='&#xE721;' FontFamily='Segoe MDL2 Assets' FontSize='12' Foreground='{DynamicResource T_TextMuted}' VerticalAlignment='Center' Margin='0,0,6,0'/>
     <Grid>
      <TextBlock x:Name='SearchHint' Foreground='{DynamicResource T_TextMuted}' FontSize='12' VerticalAlignment='Center' IsHitTestVisible='False'/>
      <TextBox x:Name='SearchInput' Background='Transparent' BorderThickness='0' Foreground='{DynamicResource T_TextPrimary}' CaretBrush='{DynamicResource T_AccentBg}' FontSize='12' VerticalAlignment='Center'/>
     </Grid>
    </DockPanel>
   </Border>
   <DockPanel DockPanel.Dock='Bottom' Margin='0,12,0,0'>
    <Button x:Name='BtnClear' DockPanel.Dock='Right' Style='{StaticResource SecBtn}'/>
    <StackPanel Orientation='Horizontal'><Button x:Name='BtnCopy' Style='{StaticResource SecBtn}' Margin='0,0,6,0'/><Button x:Name='BtnExport' Style='{StaticResource SecBtn}'/></StackPanel>
   </DockPanel>
   <Grid>
    <TextBlock x:Name='EmptyTxt' Foreground='{DynamicResource T_TextMuted}' FontSize='12' TextAlignment='Center' HorizontalAlignment='Center' VerticalAlignment='Center' Visibility='Collapsed'/>
    <ScrollViewer VerticalScrollBarVisibility='Auto'><StackPanel x:Name='ItemsHost'/></ScrollViewer>
   </Grid>
  </DockPanel>
 </Border>
</Window>";

            _modalOpen = true;
            try
            {
                var ld = LoadXaml(lxml);
                ApplyTheme(ld, _cfg.Theme);
                string baseTitle = T(isHist ? "histTitle" : "favTitle");
                var titleTb = (TextBlock)ld.FindName("DlgTitle");
                var emptyTb = (TextBlock)ld.FindName("EmptyTxt");
                emptyTb.Text = T(isHist ? "histEmpty" : "favEmpty");
                var hintTb = (TextBlock)ld.FindName("SearchHint"); hintTb.Text = T("histSearch");
                var search = (TextBox)ld.FindName("SearchInput");
                var btnCopy = (Button)ld.FindName("BtnCopy"); btnCopy.Content = T("copyAll");
                var btnExport = (Button)ld.FindName("BtnExport"); btnExport.Content = T("exportBtn");
                var btnClear = (Button)ld.FindName("BtnClear"); btnClear.Content = T("clearAll");
                var host = (StackPanel)ld.FindName("ItemsHost");

                Action rebuild = null;
                Func<List<Tuple<string, string, string, string, string>>> getFiltered = () =>
                {
                    string q = (search.Text ?? "").Trim().ToLowerInvariant();
                    var res = new List<Tuple<string, string, string, string, string>>();
                    if (isHist)
                    {
                        foreach (var it in _history)
                            if (q.Length == 0 || (it.Title + " " + it.Artist).ToLowerInvariant().Contains(q))
                                res.Add(Tuple.Create(it.Id, it.Title, it.Artist, it.App, it.PlayedAt));
                    }
                    else
                    {
                        foreach (var it in _likes)
                            if (q.Length == 0 || (it.Title + " " + it.Artist).ToLowerInvariant().Contains(q))
                                res.Add(Tuple.Create(it.Key, it.Title, it.Artist, it.App, it.LikedAt));
                    }
                    return res;
                };

                rebuild = () =>
                {
                    host.Children.Clear();
                    int total = isHist ? _history.Count : _likes.Count;
                    titleTb.Text = baseTitle + " (" + total + ")";
                    var items = getFiltered();
                    if (items.Count == 0)
                    {
                        emptyTb.Visibility = Visibility.Visible;
                        btnCopy.IsEnabled = false; btnExport.IsEnabled = false; btnClear.IsEnabled = total > 0;
                        return;
                    }
                    emptyTb.Visibility = Visibility.Collapsed;
                    btnCopy.IsEnabled = true; btnExport.IsEnabled = true; btnClear.IsEnabled = true;
                    foreach (var it in items)
                    {
                        string idCopy = it.Item1;
                        var row = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 7, 6, 7), Margin = new Thickness(0, 0, 0, 6), BorderThickness = new Thickness(1) };
                        row.SetResourceReference(Border.BackgroundProperty, "T_CtrlBg");
                        row.SetResourceReference(Border.BorderBrushProperty, "T_ArtBorder");
                        var dp = new DockPanel();
                        var del = new Button { Content = "\uE74D", FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 11, Width = 26, Height = 26, Cursor = Cursors.Hand, ToolTip = T("remove"), Background = Brushes.Transparent, BorderThickness = new Thickness(0) };
                        del.SetResourceReference(Control.ForegroundProperty, "T_TextMuted");
                        del.Click += (s, e) =>
                        {
                            if (isHist) { _history.RemoveAll(x => x.Id == idCopy); SaveHistory(); }
                            else { _likes.RemoveAll(x => x.Key == idCopy); SaveLikes(); SetLikeUI(); }
                            rebuild();
                        };
                        DockPanel.SetDock(del, Dock.Right); dp.Children.Add(del);
                        if (isHist && !string.IsNullOrEmpty(it.Item5))
                        {
                            var ts = new TextBlock { Text = it.Item5, FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 4, 0) };
                            ts.SetResourceReference(TextBlock.ForegroundProperty, "T_TextMuted");
                            DockPanel.SetDock(ts, Dock.Right); dp.Children.Add(ts);
                        }
                        var sp = new StackPanel();
                        var t1 = new TextBlock { Text = it.Item2, FontSize = 12.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
                        t1.SetResourceReference(TextBlock.ForegroundProperty, "T_TextPrimary"); sp.Children.Add(t1);
                        string sub = !string.IsNullOrEmpty(it.Item3) ? it.Item3 : it.Item4;
                        if (!string.IsNullOrEmpty(sub))
                        {
                            var t2 = new TextBlock { Text = sub, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
                            t2.SetResourceReference(TextBlock.ForegroundProperty, "T_TextSecondary"); sp.Children.Add(t2);
                        }
                        dp.Children.Add(sp); row.Child = dp; host.Children.Add(row);
                    }
                };

                search.TextChanged += (s, e) => { hintTb.Visibility = string.IsNullOrEmpty(search.Text) ? Visibility.Visible : Visibility.Collapsed; rebuild(); };
                btnCopy.Click += (s, e) =>
                {
                    var items = getFiltered(); if (items.Count == 0) return;
                    var sb = new StringBuilder();
                    foreach (var it in items) sb.AppendLine(!string.IsNullOrEmpty(it.Item3) ? it.Item3 + " - " + it.Item2 : it.Item2);
                    Clipboard.SetText(sb.ToString().TrimEnd());
                    btnCopy.Content = T("copied");
                };
                btnExport.Click += (s, e) =>
                {
                    var items = getFiltered(); if (items.Count == 0) return;
                    var sfd = new SaveFileDialog { FileName = isHist ? "EchoWidget_History" : "EchoWidget_Favorites", Filter = "Text (*.txt)|*.txt|CSV (*.csv)|*.csv", DefaultExt = ".txt" };
                    if (sfd.ShowDialog() == true)
                    {
                        bool csv = string.Equals(PathIO.GetExtension(sfd.FileName), ".csv", StringComparison.OrdinalIgnoreCase);
                        var lines = new List<string>();
                        if (csv)
                        {
                            lines.Add("Title,Artist,App," + (isHist ? "PlayedAt" : "LikedAt"));
                            foreach (var it in items)
                                lines.Add(CsvEsc(it.Item2) + "," + CsvEsc(it.Item3) + "," + CsvEsc(it.Item4) + "," + CsvEsc(it.Item5));
                        }
                        else
                        {
                            foreach (var it in items)
                            {
                                string b = !string.IsNullOrEmpty(it.Item3) ? it.Item3 + " - " + it.Item2 : it.Item2;
                                lines.Add(isHist && !string.IsNullOrEmpty(it.Item5) ? "[" + it.Item5 + "] " + b : b);
                            }
                        }
                        File.WriteAllLines(sfd.FileName, lines, new UTF8Encoding(true));
                        btnExport.Content = T("exported");
                    }
                };
                btnClear.Click += (s, e) => { if (isHist) { _history.Clear(); SaveHistory(); } else { _likes.Clear(); SaveLikes(); SetLikeUI(); } rebuild(); };
                ((Button)ld.FindName("DlgClose")).Click += (s, e) => ld.Close();
                ld.MouseLeftButtonDown += (s, e) => { try { ld.DragMove(); } catch { } };
                rebuild();
                ld.ShowDialog();
            }
            finally { _modalOpen = false; }
        }

        private static string CsvEsc(string v) { return "\"" + (v ?? "").Replace("\"", "\"\"") + "\""; }

        private void ShowSettings()
        {
            string origTheme = _cfg.Theme, origBm = _cfg.BookmarkColor;
            bool origBw = _cfg.BwArt;
            _modalOpen = true;
            try
            {
                const string sxml = @"
<Window xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
        xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
        Width='408' SizeToContent='Height' MaxHeight='690' WindowStyle='None' AllowsTransparency='True'
        Background='Transparent' ResizeMode='NoResize' WindowStartupLocation='CenterScreen'
        Topmost='True' ShowInTaskbar='False'>
 <Window.Resources>
  <Style TargetType='TextBlock'><Setter Property='Foreground' Value='{DynamicResource T_TextPrimary}'/><Setter Property='FontSize' Value='12'/></Style>
  <Style TargetType='CheckBox'><Setter Property='Foreground' Value='{DynamicResource T_TextPrimary}'/><Setter Property='FontSize' Value='12'/><Setter Property='Cursor' Value='Hand'/>
   <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='CheckBox'>
    <StackPanel Orientation='Horizontal' VerticalAlignment='Center' Background='Transparent'>
     <Border x:Name='box' Width='16' Height='16' CornerRadius='4' Background='{DynamicResource T_CtrlBg}' BorderBrush='{DynamicResource T_CtrlBorder}' BorderThickness='1' Margin='0,0,8,0'>
      <Path x:Name='chk' Data='M 3,8 L 6.5,11.5 L 12.5,4' Stroke='{DynamicResource T_AccentFg}' StrokeThickness='2' StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round' Visibility='Collapsed'/>
     </Border><ContentPresenter VerticalAlignment='Center'/>
    </StackPanel>
    <ControlTemplate.Triggers>
     <Trigger Property='IsChecked' Value='True'><Setter TargetName='box' Property='Background' Value='{DynamicResource T_AccentBg}'/><Setter TargetName='box' Property='BorderBrush' Value='{DynamicResource T_AccentBg}'/><Setter TargetName='chk' Property='Visibility' Value='Visible'/></Trigger>
     <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='box' Property='BorderBrush' Value='{DynamicResource T_AccentBg}'/></Trigger>
    </ControlTemplate.Triggers>
   </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='ComboBoxItem'><Setter Property='Foreground' Value='{DynamicResource T_TextPrimary}'/><Setter Property='Background' Value='{DynamicResource T_CtrlBg}'/><Setter Property='Padding' Value='10,6'/><Setter Property='Cursor' Value='Hand'/>
   <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ComboBoxItem'>
    <Border x:Name='bd' Background='{TemplateBinding Background}' Padding='{TemplateBinding Padding}'><ContentPresenter/></Border>
    <ControlTemplate.Triggers>
     <Trigger Property='IsSelected' Value='True'><Setter TargetName='bd' Property='Background' Value='{DynamicResource T_SelBg}'/></Trigger>
     <Trigger Property='IsHighlighted' Value='True'><Setter TargetName='bd' Property='Background' Value='{DynamicResource T_AccentBg}'/><Setter Property='Foreground' Value='{DynamicResource T_AccentFg}'/></Trigger>
    </ControlTemplate.Triggers>
   </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style TargetType='ComboBox'><Setter Property='Foreground' Value='{DynamicResource T_TextPrimary}'/><Setter Property='Background' Value='{DynamicResource T_CtrlBg}'/><Setter Property='BorderBrush' Value='{DynamicResource T_CtrlBorder}'/><Setter Property='BorderThickness' Value='1'/><Setter Property='Height' Value='30'/><Setter Property='Cursor' Value='Hand'/>
   <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ComboBox'>
    <Grid>
     <ToggleButton Focusable='False' ClickMode='Press' IsChecked='{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}'>
      <ToggleButton.Template><ControlTemplate TargetType='ToggleButton'>
       <Border x:Name='bd' Background='{DynamicResource T_CtrlBg}' BorderBrush='{DynamicResource T_CtrlBorder}' BorderThickness='1' CornerRadius='8'>
        <TextBlock Text='&#xE70D;' FontFamily='Segoe MDL2 Assets' FontSize='10' Foreground='{DynamicResource T_TextSecondary}' HorizontalAlignment='Right' VerticalAlignment='Center' Margin='0,0,10,0'/>
       </Border>
       <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='bd' Property='BorderBrush' Value='{DynamicResource T_AccentBg}'/></Trigger></ControlTemplate.Triggers>
      </ControlTemplate></ToggleButton.Template>
     </ToggleButton>
     <ContentPresenter IsHitTestVisible='False' Margin='10,0,28,0' VerticalAlignment='Center' Content='{TemplateBinding SelectionBoxItem}' ContentTemplate='{TemplateBinding SelectionBoxItemTemplate}'/>
     <Popup Placement='Bottom' IsOpen='{TemplateBinding IsDropDownOpen}' AllowsTransparency='True' Focusable='False' PopupAnimation='Fade'>
      <Border Margin='0,2,0,0' MinWidth='{TemplateBinding ActualWidth}' Background='{DynamicResource T_CtrlBg}' BorderBrush='{DynamicResource T_CtrlBorder}' BorderThickness='1' CornerRadius='8'><StackPanel IsItemsHost='True'/></Border>
     </Popup>
    </Grid>
   </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='SaveBtn' TargetType='Button'><Setter Property='Background' Value='{DynamicResource T_AccentBg}'/><Setter Property='Foreground' Value='{DynamicResource T_AccentFg}'/><Setter Property='FontWeight' Value='SemiBold'/><Setter Property='FontSize' Value='13'/><Setter Property='Height' Value='34'/><Setter Property='Cursor' Value='Hand'/>
   <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Border x:Name='b' Background='{TemplateBinding Background}' CornerRadius='8'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
    <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource T_AccentHover}'/></Trigger></ControlTemplate.Triggers>
   </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='SecBtn' TargetType='Button'><Setter Property='Background' Value='{DynamicResource T_CtrlBg}'/><Setter Property='Foreground' Value='{DynamicResource T_TextPrimary}'/><Setter Property='BorderBrush' Value='{DynamicResource T_CtrlBorder}'/><Setter Property='BorderThickness' Value='1'/><Setter Property='FontSize' Value='12'/><Setter Property='Height' Value='32'/><Setter Property='Cursor' Value='Hand'/>
   <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Border x:Name='b' Background='{TemplateBinding Background}' BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}' CornerRadius='8'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
    <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='{DynamicResource T_AccentBg}'/><Setter TargetName='b' Property='Background' Value='{DynamicResource T_HoverBg}'/></Trigger></ControlTemplate.Triggers>
   </ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='DlgCloseBtn' TargetType='Button'><Setter Property='Background' Value='Transparent'/><Setter Property='Foreground' Value='{DynamicResource T_TopBtnFg}'/><Setter Property='FontFamily' Value='Segoe MDL2 Assets'/><Setter Property='FontSize' Value='10'/><Setter Property='Width' Value='24'/><Setter Property='Height' Value='24'/><Setter Property='Cursor' Value='Hand'/>
   <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'><Border x:Name='b' Background='{TemplateBinding Background}' CornerRadius='6'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
    <ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Background' Value='{DynamicResource T_HoverBg}'/><Setter Property='Foreground' Value='{DynamicResource T_TextPrimary}'/></Trigger></ControlTemplate.Triggers>
   </ControlTemplate></Setter.Value></Setter>
  </Style>
 </Window.Resources>
 <Border x:Name='RootCard' Margin='8' CornerRadius='14' Background='{DynamicResource T_DlgBg}' BorderBrush='{DynamicResource T_Border}' BorderThickness='1' Padding='18,14'>
  <Border.Effect><DropShadowEffect Color='#FF000000' BlurRadius='14' ShadowDepth='2' Opacity='0.6'/></Border.Effect>
  <DockPanel>
   <DockPanel DockPanel.Dock='Top' Margin='0,0,0,12'>
    <Button x:Name='DlgClose' DockPanel.Dock='Right' Style='{StaticResource DlgCloseBtn}' Content='&#xE8BB;'/>
    <TextBlock x:Name='DlgTitle' FontSize='15' FontWeight='SemiBold' Foreground='{DynamicResource T_TextPrimary}' VerticalAlignment='Center'/>
   </DockPanel>
   <StackPanel DockPanel.Dock='Bottom' Margin='0,10,0,0'>
    <Button x:Name='BtnSave' Style='{StaticResource SaveBtn}'/>
    <DockPanel Margin='0,9,0,0'>
     <Button x:Name='BtnCheckUpd' DockPanel.Dock='Right' Style='{StaticResource SecBtn}' Height='24' Padding='8,0' FontSize='10.5'/>
     <StackPanel Orientation='Horizontal' VerticalAlignment='Center'>
      <TextBlock x:Name='TxtVer' FontSize='10.5' Foreground='{DynamicResource T_TextMuted}'/>
      <TextBlock Text=' · ' FontSize='10.5' Foreground='{DynamicResource T_TextMuted}'/>
      <TextBlock x:Name='LinkGh' Text='GitHub' FontSize='10.5' Foreground='{DynamicResource T_AccentBg}' TextDecorations='Underline' Cursor='Hand'/>
     </StackPanel>
    </DockPanel>
   </StackPanel>
   <ScrollViewer VerticalScrollBarVisibility='Auto' MaxHeight='510'>
    <StackPanel Margin='0,0,2,0'>
     <TextBlock x:Name='LblTheme' Foreground='{DynamicResource T_TextSecondary}' Margin='0,0,0,4'/>
     <ComboBox x:Name='CmbTheme' Margin='0,0,0,8'/>
     <CheckBox x:Name='ChkBwArt' Margin='0,0,0,10'/>
     <TextBlock x:Name='LblHideMode' Foreground='{DynamicResource T_TextSecondary}' Margin='0,0,0,4'/>
     <ComboBox x:Name='CmbHideMode' Margin='0,0,0,10'/>
     <StackPanel x:Name='BookmarkPanel' Margin='0,0,0,10'>
      <TextBlock x:Name='LblBookmarkColor' Foreground='{DynamicResource T_TextSecondary}' Margin='0,0,0,5'/>
      <StackPanel x:Name='SwatchesHost' Orientation='Horizontal'/>
     </StackPanel>
     <TextBlock x:Name='LblHideAnim' Foreground='{DynamicResource T_TextSecondary}' Margin='0,0,0,4'/>
     <DockPanel Margin='0,0,0,10'>
      <Button x:Name='BtnPreviewAnim' DockPanel.Dock='Right' Style='{StaticResource SecBtn}' Width='34' Height='30' Margin='6,0,0,0' FontFamily='Segoe MDL2 Assets' Content='&#xE768;'/>
      <ComboBox x:Name='CmbHideAnim'/>
     </DockPanel>
     <TextBlock x:Name='LblLang' Foreground='{DynamicResource T_TextSecondary}' Margin='0,0,0,4'/>
     <ComboBox x:Name='CmbLang' Margin='0,0,0,10'/>
     <CheckBox x:Name='ChkAuto' Margin='0,0,0,8'/>
     <TextBlock x:Name='LblDelay' Foreground='{DynamicResource T_TextSecondary}' Margin='0,0,0,4'/>
     <ComboBox x:Name='CmbDelay' Margin='0,0,0,10'/>
     <CheckBox x:Name='ChkTop' Margin='0,0,0,8'/>
     <CheckBox x:Name='ChkLockPos' Margin='0,0,0,12'/>
     <Grid Margin='0,0,0,8'><Grid.ColumnDefinitions><ColumnDefinition Width='*'/><ColumnDefinition Width='8'/><ColumnDefinition Width='*'/></Grid.ColumnDefinitions>
      <Button x:Name='BtnFavs' Grid.Column='0' Style='{StaticResource SecBtn}'/>
      <Button x:Name='BtnHist' Grid.Column='2' Style='{StaticResource SecBtn}'/>
     </Grid>
     <Grid Margin='0,0,0,2'><Grid.ColumnDefinitions><ColumnDefinition Width='*'/><ColumnDefinition Width='6'/><ColumnDefinition Width='*'/><ColumnDefinition Width='6'/><ColumnDefinition Width='*'/></Grid.ColumnDefinitions>
      <Button x:Name='BtnResetPos' Grid.Column='0' Style='{StaticResource SecBtn}' FontSize='11'/>
      <Button x:Name='BtnResetCfg' Grid.Column='2' Style='{StaticResource SecBtn}' FontSize='11'/>
      <Button x:Name='BtnRmLinks' Grid.Column='4' Style='{StaticResource SecBtn}' FontSize='11'/>
     </Grid>
    </StackPanel>
   </ScrollViewer>
  </DockPanel>
 </Border>
</Window>";

                var d = LoadXaml(sxml);
                ApplyTheme(d, _cfg.Theme);
                bool en = _cfg.Lang == "en";

                ((TextBlock)d.FindName("DlgTitle")).Text = T("settings");
                ((TextBlock)d.FindName("LblTheme")).Text = T("theme");
                ((TextBlock)d.FindName("LblHideMode")).Text = T("hideMode");
                ((TextBlock)d.FindName("LblBookmarkColor")).Text = T("bookmarkColor");
                ((TextBlock)d.FindName("LblHideAnim")).Text = T("hideAnim");
                ((Button)d.FindName("BtnPreviewAnim")).ToolTip = T("previewAnim");
                ((TextBlock)d.FindName("LblLang")).Text = T("lang");
                ((TextBlock)d.FindName("LblDelay")).Text = T("delay");
                ((Button)d.FindName("BtnSave")).Content = T("save");
                ((TextBlock)d.FindName("TxtVer")).Text = "v" + AppVersion;

                var cmbTheme = (ComboBox)d.FindName("CmbTheme");
                foreach (string tid in _themeOrder) cmbTheme.Items.Add(en ? _themes[tid].NameEn : _themes[tid].NameRu);
                cmbTheme.SelectedIndex = Math.Max(0, Array.IndexOf(_themeOrder, _cfg.Theme));

                var chkBw = (CheckBox)d.FindName("ChkBwArt"); chkBw.Content = T("bwArt"); chkBw.IsChecked = _cfg.BwArt;
                chkBw.Click += (s, e) => RenderArt(chkBw.IsChecked == true);
                cmbTheme.SelectionChanged += (s, e) =>
                {
                    if (cmbTheme.SelectedIndex < 0) return;
                    string pid = _themeOrder[cmbTheme.SelectedIndex];
                    ApplyTheme(d, pid); ApplyTheme(_win, pid); RenderArt(chkBw.IsChecked == true);
                };

                var cmbHideMode = (ComboBox)d.FindName("CmbHideMode");
                var bmPanel = (StackPanel)d.FindName("BookmarkPanel");
                cmbHideMode.Items.Add(T("hideModeNo")); cmbHideMode.Items.Add(T("hideModeYes"));
                cmbHideMode.SelectedIndex = _cfg.AutoHide ? 1 : 0;
                Action updateHm = () => { bool on = cmbHideMode.SelectedIndex == 1; bmPanel.IsEnabled = on; bmPanel.Opacity = on ? 1.0 : 0.4; };
                cmbHideMode.SelectionChanged += (s, e) => updateHm();
                updateHm();

                string selBm = _cfg.BookmarkColor;
                var swHost = (StackPanel)d.FindName("SwatchesHost");
                var swBorders = new Dictionary<string, Border>();
                Action updateSw = () =>
                {
                    foreach (var kv in swBorders)
                    {
                        kv.Value.SetResourceReference(Border.BorderBrushProperty, kv.Key == selBm ? "T_AccentBg" : "T_CtrlBorder");
                        kv.Value.BorderThickness = new Thickness(kv.Key == selBm ? 2 : 1);
                    }
                };
                foreach (string cid in _bmOrder)
                {
                    string cCopy = cid;
                    var ci = _bmColors[cid];
                    var o = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(14), Margin = new Thickness(0, 0, 8, 0), Padding = new Thickness(3), Cursor = Cursors.Hand, Background = Brushes.Transparent, ToolTip = en ? ci.NameEn : ci.NameRu };
                    o.Child = new Border { CornerRadius = new CornerRadius(10), Background = NewBrush(ci.Bg), BorderBrush = NewBrush(ci.Border), BorderThickness = new Thickness(1) };
                    o.MouseLeftButtonDown += (s, e) => { selBm = cCopy; updateSw(); ApplyBookmarkColor(selBm); };
                    swBorders[cid] = o; swHost.Children.Add(o);
                }
                updateSw();

                var cmbAnim = (ComboBox)d.FindName("CmbHideAnim");
                foreach (string aid in _animOrder) cmbAnim.Items.Add(en ? _anims[aid].NameEn : _anims[aid].NameRu);
                cmbAnim.SelectedIndex = Math.Max(0, Array.IndexOf(_animOrder, _cfg.HideAnim));
                ((Button)d.FindName("BtnPreviewAnim")).Click += (s, e) =>
                {
                    if (cmbAnim.SelectedIndex < 0) return;
                    string aid = _animOrder[cmbAnim.SelectedIndex];
                    _isHiddenByAuto = false; HideBookmarkTab();
                    AnimateWidget(false, false, aid, "preview_show");
                };

                var cmbLang = (ComboBox)d.FindName("CmbLang"); cmbLang.Items.Add("Русский"); cmbLang.Items.Add("English"); cmbLang.SelectedIndex = en ? 1 : 0;
                var chkAuto = (CheckBox)d.FindName("ChkAuto"); chkAuto.Content = T("auto"); chkAuto.IsChecked = File.Exists(_startupLnk);
                var cmbDelay = (ComboBox)d.FindName("CmbDelay");
                foreach (int v in new[] { 0, 10, 30, 60 }) cmbDelay.Items.Add(v);
                cmbDelay.SelectedItem = _cfg.Delay; if (cmbDelay.SelectedIndex < 0) cmbDelay.SelectedIndex = 0;
                var chkTop = (CheckBox)d.FindName("ChkTop"); chkTop.Content = T("top"); chkTop.IsChecked = _cfg.Topmost;
                var chkLock = (CheckBox)d.FindName("ChkLockPos"); chkLock.Content = T("lockPos"); chkLock.IsChecked = _cfg.LockPos;

                var btnFavs = (Button)d.FindName("BtnFavs"); btnFavs.Content = "♥  " + T("favBtn") + " (" + _likes.Count + ")";
                var btnHist = (Button)d.FindName("BtnHist"); btnHist.Content = "◷  " + T("histBtn") + " (" + _history.Count + ")";
                btnFavs.Click += (s, e) => { string old = _cfg.Theme; _cfg.Theme = _themeOrder[Math.Max(0, cmbTheme.SelectedIndex)]; ShowListDialog(false); _modalOpen = true; _cfg.Theme = old; btnFavs.Content = "♥  " + T("favBtn") + " (" + _likes.Count + ")"; };
                btnHist.Click += (s, e) => { string old = _cfg.Theme; _cfg.Theme = _themeOrder[Math.Max(0, cmbTheme.SelectedIndex)]; ShowListDialog(true); _modalOpen = true; _cfg.Theme = old; btnHist.Content = "◷  " + T("histBtn") + " (" + _history.Count + ")"; };

                ((Button)d.FindName("BtnResetPos")).Content = T("resetPos");
                ((Button)d.FindName("BtnResetPos")).Click += (s, e) => { _win.Left = 100; _win.Top = 100; _cfg.Left = 100; _cfg.Top = 100; SaveConfig(); };
                ((Button)d.FindName("BtnResetCfg")).Content = T("resetCfg");
                ((Button)d.FindName("BtnResetCfg")).Click += (s, e) =>
                {
                    if (Forms.MessageBox.Show(T("confirmReset"), "Echo Widget", Forms.MessageBoxButtons.YesNo, Forms.MessageBoxIcon.Question) == Forms.DialogResult.Yes)
                    {
                        _cfg.Theme = "mono"; _cfg.BwArt = false; _cfg.AutoHide = false; _cfg.BookmarkColor = "white";
                        _cfg.HideAnim = "float"; _cfg.Topmost = true; _cfg.LockPos = false; _cfg.Delay = 0; _cfg.Left = 100; _cfg.Top = 100;
                        _win.Left = 100; _win.Top = 100; _win.Topmost = true;
                        ApplyTheme(_win, _cfg.Theme); ApplyBookmarkColor(_cfg.BookmarkColor); RenderArt();
                        if (_autoHideTimer.IsEnabled) _autoHideTimer.Stop();
                        SaveConfig(); SetLang(); Refresh(); CheckAutoHide();
                        d.DialogResult = false;
                    }
                };
                ((Button)d.FindName("BtnRmLinks")).Content = T("rmLinks");
                ((Button)d.FindName("BtnRmLinks")).Click += (s, e) =>
                {
                    try { File.Delete(_startupLnk); } catch { }
                    try { File.Delete(_desktopLnk); } catch { }
                    chkAuto.IsChecked = false; _cfg.DesktopShortcutCreated = true; SaveConfig();
                    Forms.MessageBox.Show(T("linksRemoved"), "Echo Widget", Forms.MessageBoxButtons.OK, Forms.MessageBoxIcon.Information);
                };

                ((TextBlock)d.FindName("LinkGh")).MouseLeftButtonDown += (s, e) => { try { Process.Start(RepoUrl); } catch { } };
                var btnUpd = (Button)d.FindName("BtnCheckUpd"); btnUpd.Content = T("checkUpd");
                btnUpd.Click += (s, e) =>
                {
                    try
                    {
                        ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                        var req = (HttpWebRequest)WebRequest.Create("https://api.github.com/repos/" + RepoSlug + "/releases/latest");
                        req.UserAgent = "EchoWidget/" + AppVersion; req.Timeout = 4000;
                        using (var resp = req.GetResponse())
                        using (var sr = new StreamReader(resp.GetResponseStream()))
                        {
                            string json = sr.ReadToEnd();
                            var m = System.Text.RegularExpressions.Regex.Match(json, "\"tag_name\"\\s*:\\s*\"v?([^\"]+)\"");
                            if (m.Success && m.Groups[1].Value != AppVersion) btnUpd.Content = T("updNew") + ": v" + m.Groups[1].Value;
                            else btnUpd.Content = T("updUpToDate") + " v" + AppVersion;
                        }
                    }
                    catch { btnUpd.Content = T("updFail"); }
                };

                ((Button)d.FindName("DlgClose")).Click += (s, e) => d.DialogResult = false;
                ((Button)d.FindName("BtnSave")).Click += (s, e) => d.DialogResult = true;
                d.MouseLeftButtonDown += (s, e) => { try { d.DragMove(); } catch { } };

                if (d.ShowDialog() == true)
                {
                    _cfg.Theme = _themeOrder[Math.Max(0, cmbTheme.SelectedIndex)];
                    _cfg.BwArt = chkBw.IsChecked == true;
                    _cfg.BookmarkColor = selBm;
                    _cfg.HideAnim = _animOrder[Math.Max(0, cmbAnim.SelectedIndex)];
                    _cfg.Lang = cmbLang.SelectedIndex == 1 ? "en" : "ru";
                    _cfg.Delay = Convert.ToInt32(cmbDelay.SelectedItem);
                    _cfg.Topmost = chkTop.IsChecked == true;
                    _cfg.LockPos = chkLock.IsChecked == true;
                    _cfg.AutoHide = cmbHideMode.SelectedIndex == 1;
                    _win.Topmost = _cfg.Topmost;
                    ApplyTheme(_win, _cfg.Theme); ApplyBookmarkColor(_cfg.BookmarkColor); RenderArt();
                    if (chkAuto.IsChecked == true) NativeAudio.CreateShortcut(_startupLnk, _exePath, "autostart", 7, "Echo Widget");
                    else try { File.Delete(_startupLnk); } catch { }
                    SaveConfig(); SetLang(); Refresh(); CheckAutoHide();
                    if (_cfg.AutoHide && !_autoHideTimer.IsEnabled) _autoHideTimer.Start();
                    else if (!_cfg.AutoHide && !_isHiddenByAuto && _autoHideTimer.IsEnabled) _autoHideTimer.Stop();
                }
                else
                {
                    ApplyTheme(_win, origTheme); ApplyBookmarkColor(origBm); RenderArt(origBw);
                }
            }
            finally { _modalOpen = false; }
        }
    }

    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            bool created;
            using (var mutex = new Mutex(true, "EchoWidgetSingle", out created))
            {
                if (!created) return 0;
                try
                {
                    bool isAuto = false;
                    if (args != null)
                        foreach (string a in args)
                            if (string.Equals(a, "autostart", StringComparison.OrdinalIgnoreCase)) isAuto = true;

                    new EchoWidgetController(Assembly.GetExecutingAssembly().Location, isAuto).Run();
                    return 0;
                }
                catch (Exception ex)
                {
                    Forms.MessageBox.Show(ex.Message, "Ошибка Echo Widget", Forms.MessageBoxButtons.OK, Forms.MessageBoxIcon.Error);
                    return 1;
                }
            }
        }
    }
}
