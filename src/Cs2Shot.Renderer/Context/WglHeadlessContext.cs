using System.Runtime.InteropServices;
using OpenTK;
using OpenTK.Graphics.OpenGL;

namespace Cs2Shot.Renderer.Context;

/// <summary>
/// Creates a hidden, focus-free Win32 window and upgrades to an OpenGL 4.6 Core Profile WGL context.
/// </summary>
public sealed class WglHeadlessContext : IGlContext
{
    private const uint WsPopup = 0x80000000;
    private const uint CsOwnDc = 0x0020;
    private const int PfdTypeRgba = 0;
    private const uint PfdDrawToWindow = 0x00000004;
    private const uint PfdSupportOpenGl = 0x00000020;
    private const uint PfdDoubleBuffer = 0x00000001;
    private const int WglContextMajorVersionArb = 0x2091;
    private const int WglContextMinorVersionArb = 0x2092;
    private const int WglContextProfileMaskArb = 0x9126;
    private const int WglContextCoreProfileBitArb = 0x00000001;

    private readonly IntPtr _hwnd;
    private readonly IntPtr _hdc;
    private readonly IntPtr _hglrc;
    private readonly string _className;
    private readonly IntPtr _hInstance;
    private readonly WndProcDelegate _wndProcDelegate;
    private bool _disposed;

    public string RendererName { get; }
    public string GlVersion { get; }

    public WglHeadlessContext()
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException("WglHeadlessContext is only supported on Windows.");
        }

        _hInstance = GetModuleHandle(null);
        _className = $"Cs2ShotHiddenGl_{Guid.NewGuid():N}";
        _wndProcDelegate = DefWindowProc;

        var wndClass = new WndClassEx
        {
            cbSize = (uint)Marshal.SizeOf<WndClassEx>(),
            style = CsOwnDc,
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProcDelegate),
            hInstance = _hInstance,
            lpszClassName = _className
        };

        if (RegisterClassEx(ref wndClass) == 0)
        {
            throw new InvalidOperationException($"RegisterClassEx failed: {Marshal.GetLastWin32Error()}");
        }

        _hwnd = CreateWindowEx(
            0,
            _className,
            "cs2shot-gl",
            WsPopup,
            0, 0, 16, 16,
            IntPtr.Zero,
            IntPtr.Zero,
            _hInstance,
            IntPtr.Zero);

        if (_hwnd == IntPtr.Zero)
        {
            UnregisterClass(_className, _hInstance);
            throw new InvalidOperationException($"CreateWindowEx failed: {Marshal.GetLastWin32Error()}");
        }

        _hdc = GetDC(_hwnd);
        if (_hdc == IntPtr.Zero)
        {
            DestroyWindow(_hwnd);
            UnregisterClass(_className, _hInstance);
            throw new InvalidOperationException("GetDC returned null.");
        }

        var pfd = new PixelFormatDescriptor
        {
            nSize = (ushort)Marshal.SizeOf<PixelFormatDescriptor>(),
            nVersion = 1,
            dwFlags = PfdDrawToWindow | PfdSupportOpenGl | PfdDoubleBuffer,
            iPixelType = PfdTypeRgba,
            cColorBits = 32,
            cDepthBits = 24,
            cStencilBits = 8
        };

        var pixelFormat = ChoosePixelFormat(_hdc, ref pfd);
        if (pixelFormat == 0 || !SetPixelFormat(_hdc, pixelFormat, ref pfd))
        {
            CleanupNative();
            throw new InvalidOperationException($"SetPixelFormat failed: {Marshal.GetLastWin32Error()}");
        }

        var legacyContext = wglCreateContext(_hdc);
        if (legacyContext == IntPtr.Zero || !wglMakeCurrent(_hdc, legacyContext))
        {
            if (legacyContext != IntPtr.Zero) wglDeleteContext(legacyContext);
            CleanupNative();
            throw new InvalidOperationException($"Legacy wglCreateContext/wglMakeCurrent failed: {Marshal.GetLastWin32Error()}");
        }

        // Upgrade to OpenGL 4.6 Core Profile (fall back to 4.5 if driver rejects 4.6)
        var createAttribsPtr = wglGetProcAddress("wglCreateContextAttribsARB");
        if (createAttribsPtr == IntPtr.Zero)
        {
            _hglrc = legacyContext;
        }
        else
        {
            var createAttribs = Marshal.GetDelegateForFunctionPointer<WglCreateContextAttribsArbDelegate>(createAttribsPtr);
            IntPtr coreCtx = IntPtr.Zero;

            foreach (var (major, minor) in new[] { (4, 6), (4, 5), (4, 3) })
            {
                int[] attribs =
                [
                    WglContextMajorVersionArb, major,
                    WglContextMinorVersionArb, minor,
                    WglContextProfileMaskArb, WglContextCoreProfileBitArb,
                    0
                ];
                coreCtx = createAttribs(_hdc, IntPtr.Zero, attribs);
                if (coreCtx != IntPtr.Zero)
                {
                    break;
                }
            }

            if (coreCtx == IntPtr.Zero)
            {
                _hglrc = legacyContext;
            }
            else
            {
                wglMakeCurrent(IntPtr.Zero, IntPtr.Zero);
                wglDeleteContext(legacyContext);
                if (!wglMakeCurrent(_hdc, coreCtx))
                {
                    wglDeleteContext(coreCtx);
                    CleanupNative();
                    throw new InvalidOperationException("Failed to activate OpenGL core profile context.");
                }
                _hglrc = coreCtx;
            }
        }

        GL.LoadBindings(new WglBindingsContext());
        // Required by ValveResourceFormat.Renderer Reverse-Z depth & seamless cubemap skyboxes
        GL.ClipControl(ClipOrigin.LowerLeft, ClipDepthMode.ZeroToOne);
        GL.Enable(EnableCap.TextureCubeMapSeamless);

        RendererName = GL.GetString(StringName.Renderer) ?? "unknown";
        GlVersion = GL.GetString(StringName.Version) ?? "unknown";
    }

    public void MakeCurrent()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!wglMakeCurrent(_hdc, _hglrc))
        {
            throw new InvalidOperationException($"wglMakeCurrent failed: {Marshal.GetLastWin32Error()}");
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        wglMakeCurrent(IntPtr.Zero, IntPtr.Zero);
        if (_hglrc != IntPtr.Zero)
        {
            wglDeleteContext(_hglrc);
        }

        CleanupNative();
    }

    private void CleanupNative()
    {
        if (_hdc != IntPtr.Zero && _hwnd != IntPtr.Zero)
        {
            ReleaseDC(_hwnd, _hdc);
        }
        if (_hwnd != IntPtr.Zero)
        {
            DestroyWindow(_hwnd);
        }
        UnregisterClass(_className, _hInstance);
    }

    private sealed class WglBindingsContext : IBindingsContext
    {
        private readonly IntPtr _opengl32 = LoadLibrary("opengl32.dll");

        public IntPtr GetProcAddress(string procName)
        {
            var ptr = wglGetProcAddress(procName);
            if (IsInvalidWglPointer(ptr) && _opengl32 != IntPtr.Zero)
            {
                ptr = NativeGetProcAddress(_opengl32, procName);
            }
            return ptr;
        }

        private static bool IsInvalidWglPointer(IntPtr p) =>
            p == IntPtr.Zero || p == new IntPtr(1) || p == new IntPtr(2) || p == new IntPtr(3) || p == new IntPtr(-1);
    }

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    private delegate IntPtr WglCreateContextAttribsArbDelegate(IntPtr hDC, IntPtr hShareContext, int[] attribList);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassEx
    {
        public uint cbSize;
        public uint style;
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
    private struct PixelFormatDescriptor
    {
        public ushort nSize;
        public ushort nVersion;
        public uint dwFlags;
        public byte iPixelType;
        public byte cColorBits;
        public byte cRedBits;
        public byte cRedShift;
        public byte cGreenBits;
        public byte cGreenShift;
        public byte cBlueBits;
        public byte cBlueShift;
        public byte cAlphaBits;
        public byte cAlphaShift;
        public byte cAccumBits;
        public byte cAccumRedBits;
        public byte cAccumGreenBits;
        public byte cAccumBlueBits;
        public byte cAccumAlphaBits;
        public byte cDepthBits;
        public byte cStencilBits;
        public byte cAuxBuffers;
        public byte iLayerType;
        public byte bReserved;
        public uint dwLayerMask;
        public uint dwVisibleMask;
        public uint dwDamageMask;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadLibrary(string lpLibFileName);

    [DllImport("kernel32.dll", EntryPoint = "GetProcAddress", CharSet = CharSet.Ansi, BestFitMapping = false)]
    private static extern IntPtr NativeGetProcAddress(IntPtr hModule, string procName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WndClassEx lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool UnregisterClass(string lpClassName, IntPtr hInstance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(
        uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight,
        IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern int ChoosePixelFormat(IntPtr hdc, ref PixelFormatDescriptor ppfd);

    [DllImport("gdi32.dll", SetLastError = true)]
    private static extern bool SetPixelFormat(IntPtr hdc, int iPixelFormat, ref PixelFormatDescriptor ppfd);

    [DllImport("opengl32.dll", SetLastError = true)]
    private static extern IntPtr wglCreateContext(IntPtr hdc);

    [DllImport("opengl32.dll", SetLastError = true)]
    private static extern bool wglDeleteContext(IntPtr hglrc);

    [DllImport("opengl32.dll", SetLastError = true)]
    private static extern bool wglMakeCurrent(IntPtr hdc, IntPtr hglrc);

    [DllImport("opengl32.dll", CharSet = CharSet.Ansi)]
    private static extern IntPtr wglGetProcAddress(string lpszProc);
}
