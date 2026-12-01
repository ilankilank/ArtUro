using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace AtelierIndexDesktop;

/// <summary>
/// Schermata di caricamento nativa Win32 a comparsa istantanea (< 30ms) in stile MarkDawn.
/// Si avvia prima dell'inizializzazione e del JIT di Avalonia, Skia e SQLite.
/// </summary>
internal static class NativeSplashScreen
{
    // Delegate statico e GCHandle allocato permanentemente per impedire la Garbage Collection da parte del CLR
    private static readonly WndProcDelegate StaticWndProc = WndProc;
    private static readonly GCHandle WndProcHandle = GCHandle.Alloc(StaticWndProc);

    private static Thread? _splashThread;
    private static IntPtr _splashHwnd = IntPtr.Zero;
    private static volatile string _statusText = "Inizializzazione in corso...";
    private static volatile bool _isRunning;
    private static int _frame;
    private static readonly ManualResetEventSlim _readyEvent = new(false);

    private static readonly IntPtr DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2 = new(-4);

    public static void EnsureDpiAwareness()
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            if (!SetProcessDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2))
            {
                SetProcessDPIAware();
            }
        }
        catch { }
    }

    public static void Show()
    {
        if (!OperatingSystem.IsWindows() || _isRunning) return;

        EnsureDpiAwareness();

        _isRunning = true;
        _readyEvent.Reset();
        _splashThread = new Thread(SplashThreadProc)
        {
            IsBackground = true,
            Name = "ArtUroNativeSplash"
        };
        _splashThread.SetApartmentState(ApartmentState.STA);
        _splashThread.Start();

        // Attende che la finestra nativa sia stata creata e disegnata a video
        // prima che il thread principale proceda con il caricamento pesante di Avalonia/Skia/DB.
        _readyEvent.Wait(250);
    }

    public static void SetStatus(string status)
    {
        if (!OperatingSystem.IsWindows() || !_isRunning) return;
        _statusText = status;
        var hwnd = _splashHwnd;
        if (hwnd != IntPtr.Zero)
        {
            try
            {
                InvalidateRect(hwnd, IntPtr.Zero, false);
            }
            catch
            {
                // Ignora se la finestra è in chiusura
            }
        }
    }

    public static void Close()
    {
        if (!OperatingSystem.IsWindows() || !_isRunning) return;
        _isRunning = false;

        var hwnd = _splashHwnd;
        if (hwnd != IntPtr.Zero)
        {
            try
            {
                PostMessage(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            }
            catch
            {
                // Ignora se già chiusa
            }
        }
    }

    private static void SplashThreadProc()
    {
        EnsureDpiAwareness();

        IntPtr hInstance = IntPtr.Zero;
        string className = "ArtUro_Splash_" + Environment.ProcessId;

        try
        {
            hInstance = GetModuleHandle(null);

            var wndClass = new WNDCLASSEX
            {
                cbSize = Marshal.SizeOf<WNDCLASSEX>(),
                style = CS_HREDRAW | CS_VREDRAW,
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(StaticWndProc),
                hInstance = hInstance,
                hCursor = LoadCursor(IntPtr.Zero, (IntPtr)IDC_ARROW),
                lpszClassName = className
            };

            RegisterClassEx(ref wndClass);

            const int width = 440;
            const int height = 270;

            int x, y;
            if (GetCursorPos(out var pt) && MonitorFromPoint(pt, MONITOR_DEFAULTTOPRIMARY) is var hMon && hMon != IntPtr.Zero)
            {
                var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
                if (GetMonitorInfo(hMon, ref mi))
                {
                    var monW = mi.rcWork.Right - mi.rcWork.Left;
                    var monH = mi.rcWork.Bottom - mi.rcWork.Top;
                    x = mi.rcWork.Left + (monW - width) / 2;
                    y = mi.rcWork.Top + (monH - height) / 2;
                }
                else
                {
                    var screenW = GetSystemMetrics(SM_CXSCREEN);
                    var screenH = GetSystemMetrics(SM_CYSCREEN);
                    x = (screenW - width) / 2;
                    y = (screenH - height) / 2;
                }
            }
            else
            {
                var screenW = GetSystemMetrics(SM_CXSCREEN);
                var screenH = GetSystemMetrics(SM_CYSCREEN);
                x = (screenW - width) / 2;
                y = (screenH - height) / 2;
            }

            _splashHwnd = CreateWindowEx(
                WS_EX_TOPMOST | WS_EX_TOOLWINDOW,
                className,
                "ArtUro",
                WS_POPUP | WS_VISIBLE,
                x, y, width, height,
                IntPtr.Zero, IntPtr.Zero, hInstance, IntPtr.Zero);

            if (_splashHwnd == IntPtr.Zero)
            {
                _readyEvent.Set();
                return;
            }

            // Angoli arrotondati nativi a livello di regione di finestra (raggio 24px)
            var rgn = CreateRoundRectRgn(0, 0, width + 1, height + 1, 24, 24);
            SetWindowRgn(_splashHwnd, rgn, true);

            // Timer a 50 FPS per animazione fluida della barra di avanzamento (~20ms)
            SetTimer(_splashHwnd, (UIntPtr)1, 20, IntPtr.Zero);

            ShowWindow(_splashHwnd, SW_SHOW);
            UpdateWindow(_splashHwnd);
            _readyEvent.Set();

            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
        }
        catch (Exception ex)
        {
            _readyEvent.Set();
            System.Diagnostics.Debug.WriteLine($"[NativeSplashScreen] Errore ciclo messaggi: {ex.Message}");
        }
        finally
        {
            _splashHwnd = IntPtr.Zero;
            _isRunning = false;
            try
            {
                if (hInstance != IntPtr.Zero)
                {
                    UnregisterClass(className, hInstance);
                }
            }
            catch
            {
                // Ignora
            }
        }
    }

    private static IntPtr WndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            switch (msg)
            {
                case WM_PAINT:
                    OnPaint(hWnd);
                    return IntPtr.Zero;

                case WM_TIMER:
                    _frame++;
                    InvalidateRect(hWnd, IntPtr.Zero, false);
                    return IntPtr.Zero;

                case WM_LBUTTONDOWN:
                    ReleaseCapture();
                    SendMessage(hWnd, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
                    return IntPtr.Zero;

                case WM_DPICHANGED:
                    if (lParam != IntPtr.Zero)
                    {
                        var rect = Marshal.PtrToStructure<RECT>(lParam);
                        var newW = rect.Right - rect.Left;
                        var newH = rect.Bottom - rect.Top;
                        SetWindowPos(hWnd, IntPtr.Zero,
                            rect.Left, rect.Top,
                            newW, newH,
                            SWP_NOZORDER | SWP_NOACTIVATE);
                        var rgn = CreateRoundRectRgn(0, 0, newW + 1, newH + 1, 24, 24);
                        SetWindowRgn(hWnd, rgn, true);
                        InvalidateRect(hWnd, IntPtr.Zero, true);
                    }
                    return IntPtr.Zero;

                case WM_CLOSE:
                    KillTimer(hWnd, (UIntPtr)1);
                    DestroyWindow(hWnd);
                    _splashHwnd = IntPtr.Zero;
                    return IntPtr.Zero;

                case WM_DESTROY:
                    PostQuitMessage(0);
                    return IntPtr.Zero;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[NativeSplashScreen] Errore WndProc: {ex.Message}");
        }

        return DefWindowProc(hWnd, msg, wParam, lParam);
    }

    private static void OnPaint(IntPtr hWnd)
    {
        var hdc = BeginPaint(hWnd, out var ps);
        if (hdc == IntPtr.Zero) return;

        GetClientRect(hWnd, out var clientRect);
        int w = clientRect.Right > 0 ? clientRect.Right : 440;
        int h = clientRect.Bottom > 0 ? clientRect.Bottom : 270;

        // Double Buffering per azzerare qualsiasi sfarfallio grafico
        var memDc = CreateCompatibleDC(hdc);
        var memBmp = CreateCompatibleBitmap(hdc, w, h);
        var oldBmp = SelectObject(memDc, memBmp);

        try
        {
            // 1. Sfondo nobile chiaro (#FFFFFF)
            var bgBrush = CreateSolidBrush(RGB(255, 255, 255));
            var fullRect = new RECT { Left = 0, Top = 0, Right = w, Bottom = h };
            FillRect(memDc, ref fullRect, bgBrush);
            DeleteObject(bgBrush);

            // 2. Bordo perimetrale sottile tono caldo pergamena (#E2DCD5)
            var borderPen = CreatePen(PS_SOLID, 1, RGB(226, 220, 213));
            var nullBrush = GetStockObject(NULL_BRUSH);
            var oldPen = SelectObject(memDc, borderPen);
            var oldBrush = SelectObject(memDc, nullBrush);
            RoundRect(memDc, 0, 0, w, h, 24, 24);
            SelectObject(memDc, oldPen);
            SelectObject(memDc, oldBrush);
            DeleteObject(borderPen);

            SetBkMode(memDc, TRANSPARENT);

            // 3. Icona dell'applicazione (56x56 px con sagoma squircle e bordo caldo)
            DrawAppIcon(memDc, (w - 56) / 2, 26, 56, 56);

            // 4. Titolo "Art" (Inchiostro profondo #1F1916) + "Uro" (Amaranto nobiliare #722F37)
            var titleFont = CreateFont(27, 0, 0, 0, FW_BOLD, 0, 0, 0,
                DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS, CLEARTYPE_QUALITY,
                DEFAULT_PITCH | FF_DONTCARE, "Georgia");
            var oldFont = SelectObject(memDc, titleFont);

            GetTextExtentPoint32(memDc, "Art", 3, out var sizeArt);
            GetTextExtentPoint32(memDc, "Uro", 3, out var sizeUro);
            int totalTitleWidth = sizeArt.cx + sizeUro.cx;
            int startTitleX = (w - totalTitleWidth) / 2;
            int titleY = 96;

            SetTextColor(memDc, RGB(31, 25, 22)); // #1F1916 Inchiostro
            TextOut(memDc, startTitleX, titleY, "Art", 3);

            SetTextColor(memDc, RGB(114, 47, 55)); // #722F37 Amaranto
            TextOut(memDc, startTitleX + sizeArt.cx, titleY, "Uro", 3);

            // 5. Sottotitolo in grafite calda (#6E6259)
            var subFont = CreateFont(12, 0, 0, 0, FW_NORMAL, 0, 0, 0,
                DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS, CLEARTYPE_QUALITY,
                DEFAULT_PITCH | FF_DONTCARE, "Segoe UI");
            SelectObject(memDc, subFont);
            SetTextColor(memDc, RGB(110, 98, 89)); // #6E6259

            var subRect = new RECT { Left = 0, Top = 129, Right = w, Bottom = 149 };
            DrawText(memDc, "Repertorio d'Arte, Biblioteca & Raccolta Digitale", -1, ref subRect, DT_CENTER | DT_SINGLELINE | DT_VCENTER);

            // 6. Barra di avanzamento con traccia crema/pergamena (#ECE5DC) e cursore Amaranto / Vermiglione (#A1333E)
            const int barW = 270;
            const int barH = 4;
            var barX = (w - barW) / 2;
            const int barY = 168;

            // Traccia di sfondo
            var trackBrush = CreateSolidBrush(RGB(236, 229, 220));
            var trackRect = new RECT { Left = barX, Top = barY, Right = barX + barW, Bottom = barY + barH };
            FillRect(memDc, ref trackRect, trackBrush);
            DeleteObject(trackBrush);

            // Cursore animato a scorrimento continuo: Amaranto / Vermiglione
            const int pillW = 80;
            var pos = (_frame * 6) % (barW + pillW) - pillW;
            var pillLeft = Math.Max(barX, barX + pos);
            var pillRight = Math.Min(barX + barW, barX + pos + pillW);

            if (pillRight > pillLeft)
            {
                var pillBrush = CreateSolidBrush(RGB(161, 51, 62)); // #A1333E Amaranto vermiglio
                var pillRect = new RECT { Left = pillLeft, Top = barY, Right = pillRight, Bottom = barY + barH };
                FillRect(memDc, ref pillRect, pillBrush);
                DeleteObject(pillBrush);
            }

            // 7. Testo di stato dinamico in Ottanio profondo (#1A535C)
            var statusFont = CreateFont(12, 0, 0, 0, FW_MEDIUM, 0, 0, 0,
                DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS, CLEARTYPE_QUALITY,
                DEFAULT_PITCH | FF_DONTCARE, "Segoe UI");
            SelectObject(memDc, statusFont);
            SetTextColor(memDc, RGB(26, 83, 92)); // #1A535C Ottanio nobile

            var statusRect = new RECT { Left = 20, Top = 185, Right = w - 20, Bottom = 205 };
            DrawText(memDc, _statusText, -1, ref statusRect, DT_CENTER | DT_SINGLELINE | DT_VCENTER);

            // 8. Piè di pagina informativo in tonalità grigio caldo tenue (#A09489)
            var footerFont = CreateFont(11, 0, 0, 0, FW_NORMAL, 0, 0, 0,
                DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS, CLEARTYPE_QUALITY,
                DEFAULT_PITCH | FF_DONTCARE, "Segoe UI");
            SelectObject(memDc, footerFont);
            SetTextColor(memDc, RGB(160, 148, 137)); // #A09489

            var footerLeftRect = new RECT { Left = 20, Top = h - 28, Right = w / 2, Bottom = h - 12 };
            DrawText(memDc, "ArtUro " + ProductInfo.VersionBadge, -1, ref footerLeftRect, DT_LEFT | DT_SINGLELINE | DT_VCENTER);

            var footerRightRect = new RECT { Left = w / 2, Top = h - 28, Right = w - 20, Bottom = h - 12 };
            DrawText(memDc, "Desktop Edition", -1, ref footerRightRect, DT_RIGHT | DT_SINGLELINE | DT_VCENTER);

            // Ripristina e pulisce risorse GDI
            SelectObject(memDc, oldFont);
            DeleteObject(titleFont);
            DeleteObject(subFont);
            DeleteObject(statusFont);
            DeleteObject(footerFont);

            // BitBlt su HDC della finestra
            BitBlt(hdc, 0, 0, w, h, memDc, 0, 0, SRCCOPY);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[NativeSplashScreen] OnPaint error: {ex.Message}");
        }
        finally
        {
            SelectObject(memDc, oldBmp);
            DeleteObject(memBmp);
            DeleteDC(memDc);
            EndPaint(hWnd, ref ps);
        }
    }

    private static void DrawAppIcon(IntPtr hdc, int x, int y, int w, int h)
    {
        try
        {
            // Riquadro icona con sfondo caldo (#FAF7F2) e bordo sottile
            var boxBrush = CreateSolidBrush(RGB(250, 247, 242));
            var boxPen = CreatePen(PS_SOLID, 1, RGB(218, 208, 196));
            var oldB = SelectObject(hdc, boxBrush);
            var oldP = SelectObject(hdc, boxPen);
            RoundRect(hdc, x, y, x + w, y + h, 16, 16);
            SelectObject(hdc, oldB);
            SelectObject(hdc, oldP);
            DeleteObject(boxBrush);
            DeleteObject(boxPen);

            // Carica icona incorporata nell'eseguibile (ID 1)
            var hIcon = LoadIconFromExecutable();
            if (hIcon != IntPtr.Zero)
            {
                DrawIconEx(hdc, x + 8, y + 8, hIcon, 40, 40, 0, IntPtr.Zero, DI_NORMAL);
                DestroyIcon(hIcon);
            }
            else
            {
                // Monogramma di fallback "A" in Georgia Bold Amaranto (#722F37)
                var logoFont = CreateFont(26, 0, 0, 0, FW_BOLD, 0, 0, 0,
                    DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS, CLEARTYPE_QUALITY,
                    DEFAULT_PITCH | FF_DONTCARE, "Georgia");
                var oldF = SelectObject(hdc, logoFont);
                SetTextColor(hdc, RGB(114, 47, 55)); // #722F37
                var iconRect = new RECT { Left = x, Top = y, Right = x + w, Bottom = y + h };
                DrawText(hdc, "A", -1, ref iconRect, DT_CENTER | DT_SINGLELINE | DT_VCENTER);
                SelectObject(hdc, oldF);
                DeleteObject(logoFont);
            }
        }
        catch
        {
            // Non interrompe il disegno
        }
    }

    private static IntPtr LoadIconFromExecutable()
    {
        try
        {
            var exePath = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath))
            {
                var count = ExtractIconEx(exePath, 0, out var hLarge, out var hSmall, 1);
                if (hSmall != IntPtr.Zero) DestroyIcon(hSmall);
                if (count > 0 && hLarge != IntPtr.Zero)
                {
                    return hLarge;
                }
            }

            var assetIco = Path.Combine(AppContext.BaseDirectory, "Assets", "ArtUro-amaranto.ico");
            if (File.Exists(assetIco))
            {
                var hIcon = LoadImage(IntPtr.Zero, assetIco, IMAGE_ICON, 40, 40, LR_LOADFROMFILE);
                if (hIcon != IntPtr.Zero) return hIcon;
            }
        }
        catch
        {
            // Fallback al monogramma
        }

        return IntPtr.Zero;
    }

    private static int RGB(int r, int g, int b) => r | (g << 8) | (b << 16);

    // --- Win32 Interop Constants & Signatures ---

    private const int CS_VREDRAW = 0x0001;
    private const int CS_HREDRAW = 0x0002;
    private const int WS_POPUP = unchecked((int)0x80000000);
    private const int WS_VISIBLE = 0x10000000;
    private const int WS_EX_TOPMOST = 0x00000008;
    private const int WS_EX_TOOLWINDOW = 0x00000080;
    private const int SW_SHOW = 5;

    private const uint WM_PAINT = 0x000F;
    private const uint WM_CLOSE = 0x0010;
    private const uint WM_DESTROY = 0x0002;
    private const uint WM_TIMER = 0x0113;
    private const uint WM_LBUTTONDOWN = 0x0201;
    private const uint WM_NCLBUTTONDOWN = 0x00A1;
    private const int HTCAPTION = 2;

    private const int SM_CXSCREEN = 0;
    private const int SM_CYSCREEN = 1;
    private const int IDC_ARROW = 32512;
    private const int PS_SOLID = 0;
    private const int NULL_BRUSH = 5;
    private const int TRANSPARENT = 1;
    private const int SRCCOPY = 0x00CC0020;
    private const int DI_NORMAL = 0x0003;
    private const uint IMAGE_ICON = 1;
    private const uint LR_LOADFROMFILE = 0x00000010;

    private const int FW_NORMAL = 400;
    private const int FW_MEDIUM = 500;
    private const int FW_BOLD = 700;
    private const uint DEFAULT_CHARSET = 1;
    private const uint OUT_DEFAULT_PRECIS = 0;
    private const uint CLIP_DEFAULT_PRECIS = 0;
    private const uint CLEARTYPE_QUALITY = 5;
    private const uint DEFAULT_PITCH = 0;
    private const uint FF_DONTCARE = 0;

    private const uint DT_CENTER = 0x00000001;
    private const uint DT_VCENTER = 0x00000004;
    private const uint DT_SINGLELINE = 0x00000020;
    private const uint DT_LEFT = 0x00000000;
    private const uint DT_RIGHT = 0x00000002;

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public int cbSize;
        public int style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PAINTSTRUCT
    {
        public IntPtr hdc;
        public bool fErase;
        public RECT rcPaint;
        public bool fRestore;
        public bool fIncUpdate;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] rgbReserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int pt_x;
        public int pt_y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int x;
        public int y;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    private const uint MONITOR_DEFAULTTOPRIMARY = 0x00000001;
    private const uint WM_DPICHANGED = 0x02E0;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetProcessDpiAwarenessContext(IntPtr dpiContext);

    [DllImport("user32.dll")]
    private static extern bool SetProcessDPIAware();

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx([In] ref WNDCLASSEX lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool UnregisterClass(string lpClassName, IntPtr hInstance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(
        int dwExStyle, string lpClassName, string lpWindowName, int dwStyle,
        int x, int y, int nWidth, int nHeight,
        IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool UpdateWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProc(IntPtr hWnd, uint uMsg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage([In] ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage([In] ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int nExitCode);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool InvalidateRect(IntPtr hWnd, IntPtr lpRect, bool bErase);

    [DllImport("user32.dll")]
    private static extern IntPtr BeginPaint(IntPtr hWnd, out PAINTSTRUCT lpPaint);

    [DllImport("user32.dll")]
    private static extern bool EndPaint(IntPtr hWnd, ref PAINTSTRUCT lpPaint);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int nIndex);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadCursor(IntPtr hInstance, IntPtr lpCursorName);

    [DllImport("user32.dll")]
    private static extern UIntPtr SetTimer(IntPtr hWnd, UIntPtr nIDEvent, uint uElapse, IntPtr lpTimerFunc);

    [DllImport("user32.dll")]
    private static extern bool KillTimer(IntPtr hWnd, UIntPtr uIDEvent);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool bRedraw);

    [DllImport("user32.dll")]
    private static extern int FillRect(IntPtr hDC, [In] ref RECT lprc, IntPtr hbr);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int DrawText(IntPtr hdc, string lpchText, int cchText, ref RECT lprc, uint format);

    [DllImport("user32.dll")]
    private static extern bool DrawIconEx(IntPtr hdc, int xLeft, int yTop, IntPtr hIcon, int cxWidth, int cyWidth, uint istepIfAniCur, IntPtr hbrFlickerFreeDraw, uint diFlags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadImage(IntPtr hInst, string name, uint type, int cx, int cy, uint fuLoad);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern uint ExtractIconEx(string lpszFile, int nIconIndex, out IntPtr phiconLarge, out IntPtr phiconSmall, uint nIcons);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRoundRectRgn(int x1, int y1, int x2, int y2, int cx, int cy);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleBitmap(IntPtr hdc, int cx, int cy);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr ho);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern bool BitBlt(IntPtr hdc, int x, int y, int cx, int cy, IntPtr hdcSrc, int x1, int y1, int rop);

    [DllImport("gdi32.dll")]
    private static extern int SetBkMode(IntPtr hdc, int mode);

    [DllImport("gdi32.dll")]
    private static extern int SetTextColor(IntPtr hdc, int color);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateSolidBrush(int color);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreatePen(int iStyle, int cWidth, int color);

    [DllImport("gdi32.dll")]
    private static extern IntPtr GetStockObject(int fnObject);

    [DllImport("gdi32.dll")]
    private static extern bool RoundRect(IntPtr hdc, int left, int top, int right, int bottom, int width, int height);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateFont(
        int cHeight, int cWidth, int cEscapement, int cOrientation, int cWeight,
        uint bItalic, uint bUnderline, uint bStrikeOut, uint iCharSet,
        uint iOutPrecision, uint iClipPrecision, uint iQuality, uint iPitchAndFamily,
        string pszFaceName);

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE
    {
        public int cx;
        public int cy;
    }

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetTextExtentPoint32(IntPtr hdc, string lpString, int c, out SIZE lpSize);

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    private static extern bool TextOut(IntPtr hdc, int x, int y, string lpString, int c);
}
