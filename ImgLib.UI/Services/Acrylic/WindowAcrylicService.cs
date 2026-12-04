using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using ImgLib.UI.Services.Accessibility;

namespace ImgLib.UI.Services.Acrylic;

/// <summary>
/// 窗口级亚克力协商服务实现（design §2.4.4.B；OQ-4/OQ-8）。
/// <para>
/// 关键行为：
/// · 支持同时绑定多个窗口（主窗口与各对话框统一接入，避免只有主窗口有材质）。
/// · 默认关闭：不设置 <see cref="TopLevel.TransparencyLevelHint"/>，保持系统默认外观。
/// · 开启时按平台生成有序候选链（Win11 AcrylicBlur→Mica→Blur→None；Win10 AcrylicBlur→Blur→None；
///   macOS Blur→None；Headless/未知 None）。
/// · Windows 11 额外通过 DWM 设置系统背景类型为 Acrylic，并让标题栏/边框颜色透出背景，
///   解决“窗口客户端有模糊、标题栏仍是白色不透明”的不统一问题。
/// · 订阅 ActualTransparencyLevel 与 WindowState 变化：全屏立即 Opaque；级别丢失自动回退，不抛异常。
/// </para>
/// </summary>
internal sealed class WindowAcrylicService : IWindowAcrylicService
{
    private readonly IAcrylicStateResolver _resolver;
    private readonly IAccessibilityPreferences? _preferences;
    private readonly List<Window> _windows = new();

    private bool _enabled;

    public WindowAcrylicService(IAcrylicStateResolver resolver, IAccessibilityPreferences? preferences = null)
    {
        _resolver = resolver ?? throw new ArgumentNullException(nameof(resolver));
        _preferences = preferences;
        if (_preferences is not null)
        {
            _preferences.PreferencesChanged += OnPreferencesChanged;
        }
    }

    /// <summary>窗口级亚克力开关（默认 false）；设置后对全部已绑定窗口重新协商。</summary>
    public bool Enabled
    {
        get => _enabled;
        set
        {
            if (_enabled == value)
            {
                return;
            }

            _enabled = value;
            ReEvaluate();
        }
    }

    public AcrylicRenderState Current { get; private set; } =
        new(AcrylicSurfaceMode.TintSimulated, AcrylicWindowMode.Off, AcrylicStrength.Medium);

    public void Attach(Window window)
    {
        if (window is null)
        {
            return;
        }

        if (_windows.Contains(window))
        {
            EvaluateWindow(window);
            return;
        }

        _windows.Add(window);
        window.PropertyChanged += OnWindowPropertyChanged;
        window.Opened += OnWindowOpened;
        window.Closed += OnWindowClosed;
        EvaluateWindow(window);
    }

    /// <summary>解绑单个窗口（窗口关闭时自动调用）。</summary>
    public void Detach(Window window)
    {
        if (!_windows.Remove(window))
        {
            return;
        }

        window.PropertyChanged -= OnWindowPropertyChanged;
        window.Opened -= OnWindowOpened;
        window.Closed -= OnWindowClosed;
    }

    public void Detach()
    {
        foreach (Window window in _windows.ToArray())
        {
            Detach(window);
        }
    }

    public void ReEvaluate()
    {
        foreach (Window window in _windows.ToArray())
        {
            EvaluateWindow(window);
        }
    }

    private void EvaluateWindow(Window window)
    {
        if (!_windows.Contains(window))
        {
            return;
        }

        try
        {
            BackdropCapability capability = DetermineCapability(window);
            var signals = new AcrylicSignals(
                BackdropCapability: capability,
                ActualTransparencyLevel: window.ActualTransparencyLevel,
                WindowLevelEnabled: _enabled,
                ReduceTransparency: _preferences?.ReduceTransparency ?? false,
                HighContrast: _preferences?.HighContrast ?? false,
                IsFullScreen: window.WindowState == WindowState.FullScreen,
                SoftwareRendering: false, // 软件渲染探测留真机/B5；此处保守按硬件处理。
                FeatureEnabled: IsFeatureEnabled(window));

            Current = _resolver.Resolve(signals);
            ApplyToWindow(window, signals);
            WriteDiagnostic(window, signals);
        }
        catch (Exception ex)
        {
            // 任何协商/应用异常都不向上抛（绝不崩溃），回退为关闭状态。
            Debug.WriteLine($"[Acrylic] WindowAcrylicService 协商异常: {ex.GetType().Name}: {ex.Message}");
            try
            {
                window.TransparencyLevelHint = new[] { WindowTransparencyLevel.None };
                TryApplyWindows11Backdrop(window, hardBlocked: true);
            }
            catch
            {
                // 忽略回退失败。
            }
        }
    }

    /// <summary>
    /// 把协商结果应用到窗口。
    /// 注意：不能仅依据 <see cref="AcrylicRenderState.WindowMode"/> 决定是否请求候选链——
    /// 窗口启动时 <see cref="TopLevel.ActualTransparencyLevel"/> 通常为 Transparent，若据此判为
    /// OpaqueFallback 就永远不会设置 TransparencyLevelHint，形成“从不请求、永远不生效”的死锁。
    /// 因此这里先按“是否被硬性降级信号阻止”决定请求候选链，实际达成级别由后续属性变化回调收敛。
    /// </summary>
    private void ApplyToWindow(Window window, AcrylicSignals signals)
    {
        window.TransparencyBackgroundFallback = ResolveSurfaceBase(window);

        // 默认关闭：不设置 TransparencyLevelHint，保持系统默认外观（与既有测试契约一致）。
        if (!_enabled)
        {
            return;
        }

        bool hardBlocked = !signals.FeatureEnabled
            || signals.ReduceTransparency
            || signals.HighContrast
            || signals.IsFullScreen
            || signals.SoftwareRendering
            || signals.BackdropCapability == BackdropCapability.KnownUnsupported;

        window.TransparencyLevelHint = hardBlocked
            ? new[] { WindowTransparencyLevel.None }
            : BuildCandidateChain(window);

        // Windows 11：DWM 系统背景类型设为 Acrylic（3），同时让标题栏/边框颜色透出背景；
        // 否则 Avalonia 的 AcrylicBlur 只作用于客户端区域，系统标题栏仍是白色不透明。
        TryApplyWindows11Backdrop(window, hardBlocked);
    }

    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaBorderColor = 34;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaSystemBackdropType = 38;
    private const int DwmsbtNone = 1;
    private const int DwmsbtTransientWindow = 3;
    private const uint DwmColorNone = 0xFFFFFFFE;

    /// <summary>
    /// Windows 11 22H2+：通过 DWM 设置 Acrylic 系统背景与透明的标题栏/边框颜色。
    /// 说明：DWM API 失败不影响 Avalonia 自身的 TransparencyLevelHint 回退链。
    /// </summary>
    private static void TryApplyWindows11Backdrop(Window window, bool hardBlocked)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621))
        {
            return;
        }

        try
        {
            if (window.TryGetPlatformHandle() is not { } platformHandle
                || platformHandle.Handle == IntPtr.Zero)
            {
                return;
            }

            int backdrop = hardBlocked ? DwmsbtNone : DwmsbtTransientWindow;
            DwmSetWindowAttribute(platformHandle.Handle, DwmwaSystemBackdropType, ref backdrop, sizeof(int));

            if (hardBlocked)
            {
                return;
            }

            int useDarkMode = Application.Current?.ActualThemeVariant == ThemeVariant.Dark ? 1 : 0;
            DwmSetWindowAttribute(platformHandle.Handle, DwmwaUseImmersiveDarkMode, ref useDarkMode, sizeof(int));

            int colorNone = unchecked((int)DwmColorNone);
            DwmSetWindowAttribute(platformHandle.Handle, DwmwaBorderColor, ref colorNone, sizeof(int));
            DwmSetWindowAttribute(platformHandle.Handle, DwmwaCaptionColor, ref colorNone, sizeof(int));
        }
        catch
        {
            // DWM 不可用或句柄未就绪时忽略，由 Avalonia 透明级别回退。
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int attributeValue, int attributeSize);

    /// <summary>按平台生成有序候选链（首个被平台接受的级别生效）。</summary>
    internal static IReadOnlyList<WindowTransparencyLevel> BuildCandidateChain(TopLevel topLevel)
    {
        if (BackdropEffectAdapter.IsHeadless(topLevel))
        {
            return new[] { WindowTransparencyLevel.None };
        }

        if (OperatingSystem.IsWindows())
        {
            // Windows 11 优先 AcrylicBlur（真实背景模糊，符合“亚克力”预期），
            // Mica 仅作为不支持 AcrylicBlur 时的次选。
            return IsWindows11OrGreater()
                ? new[]
                {
                    WindowTransparencyLevel.AcrylicBlur,
                    WindowTransparencyLevel.Mica,
                    WindowTransparencyLevel.Blur,
                    WindowTransparencyLevel.None
                }
                : new[]
                {
                    WindowTransparencyLevel.AcrylicBlur,
                    WindowTransparencyLevel.Blur,
                    WindowTransparencyLevel.None
                };
        }

        if (OperatingSystem.IsMacOS())
        {
            return new[]
            {
                WindowTransparencyLevel.Blur,
                WindowTransparencyLevel.None
            };
        }

        return new[] { WindowTransparencyLevel.None };
    }

    /// <summary>Windows 11（build ≥ 22000）判定；Win10 走 AcrylicBlur 链。</summary>
    internal static bool IsWindows11OrGreater()
        => OperatingSystem.IsWindows() && OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);

    /// <summary>探测 Backdrop 能力：Headless 明确不支持，其余按未知（尝试后视觉验证）。</summary>
    private static BackdropCapability DetermineCapability(TopLevel topLevel)
        => BackdropEffectAdapter.IsHeadless(topLevel)
            ? BackdropCapability.KnownUnsupported
            : BackdropCapability.Unknown;

    /// <summary>读取亚克力特性开关（AcrylicFeatureEnabled，默认 true；解析失败按 true）。</summary>
    private static bool IsFeatureEnabled(TopLevel topLevel)
    {
        try
        {
            if (Application.Current is { } app
                && app.TryGetResource("AcrylicFeatureEnabled", app.ActualThemeVariant, out object? value)
                && value is bool enabled)
            {
                return enabled;
            }
        }
        catch
        {
            // 资源解析失败按启用处理，避免误关。
        }

        return true;
    }

    /// <summary>解析不透明回退背景 SurfaceBase（按当前主题；失败回退白/黑）。</summary>
    private static IBrush ResolveSurfaceBase(TopLevel topLevel)
    {
        try
        {
            if (Application.Current is { } app
                && app.TryGetResource("SurfaceBaseBrush", app.ActualThemeVariant, out object? value)
                && value is IBrush brush)
            {
                return brush;
            }
        }
        catch
        {
            // 忽略，走兜底。
        }

        bool dark = Application.Current?.ActualThemeVariant == ThemeVariant.Dark;
        return new SolidColorBrush(dark ? Color.Parse("#1C1C1E") : Colors.White);
    }

    /// <summary>
    /// 可选窗口级亚克力诊断日志（仅当环境变量 IMGLIB_ACRYLIC_DIAG=1 时写入系统临时目录），
    /// 用于在真实桌面上核对平台实际达成的 TransparencyLevel 与解析状态。
    /// </summary>
    private void WriteDiagnostic(Window window, AcrylicSignals signals)
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("IMGLIB_ACRYLIC_DIAG"), "1", StringComparison.Ordinal))
        {
            return;
        }

        try
        {
            string line = string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "{0:O} window={1} enabled={2} platform={3} requested={4} actual={5} windowMode={6} surfaceMode={7}",
                DateTimeOffset.Now,
                string.IsNullOrWhiteSpace(window.Title) ? window.GetType().Name : window.Title,
                _enabled,
                OperatingSystem.IsWindows() ? "Windows" : (OperatingSystem.IsMacOS() ? "macOS" : "Other"),
                window.TransparencyLevelHint is null ? "<null>" : string.Join(",", window.TransparencyLevelHint),
                window.ActualTransparencyLevel,
                Current.WindowMode,
                Current.SurfaceMode);
            File.AppendAllText(Path.Combine(Path.GetTempPath(), "imglib-acrylic-diag.log"), line + Environment.NewLine);
        }
        catch
        {
            // 诊断日志失败不影响窗口协商。
        }
    }

    private void OnWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        // 实际透明级别或窗口状态（含全屏）变化时重新协商。
        if (sender is Window window
            && (e.Property == TopLevel.ActualTransparencyLevelProperty
                || e.Property == Window.WindowStateProperty))
        {
            EvaluateWindow(window);
        }
    }

    private void OnWindowOpened(object? sender, EventArgs e)
    {
        if (sender is Window window)
        {
            // 句柄在 Opened 后才可用；此时重新应用 DWM 标题栏/边框材质。
            EvaluateWindow(window);
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        if (sender is Window window)
        {
            Detach(window);
        }
    }

    private void OnPreferencesChanged(object? sender, EventArgs e) => ReEvaluate();

    public void Dispose()
    {
        Detach();
        if (_preferences is not null)
        {
            _preferences.PreferencesChanged -= OnPreferencesChanged;
        }
    }
}
