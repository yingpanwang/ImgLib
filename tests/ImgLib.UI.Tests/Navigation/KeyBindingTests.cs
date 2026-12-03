using System;
using System.Linq;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using ImgLib.UI.Tests.TestUtilities;

namespace ImgLib.UI.Tests.Navigation;

/// <summary>
/// 任务 4.2 / spec §5.7.3 / §7.4：主窗口标准快捷键（设置 / 打开 / 导出 / Esc / Enter）与命令绑定。
/// 平台差异在 Windows 为 Control、macOS 为 Meta（design §2.5.3），断言按当前平台推导。
/// </summary>
public sealed class KeyBindingTests
{
    private static KeyModifiers PrimaryModifier
        => OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

    [AvaloniaFact]
    public void StandardKeyBindingsExistAndBindToExistingCommands()
    {
        TestResourcePalette.Ensure();

        var viewModel = MainWindowTestFactory.CreateViewModel();
        viewModel.InitializeNavigation();

        var window = new MainWindow { DataContext = viewModel };
        try
        {
            KeyBinding FindBinding(Key key, KeyModifiers modifiers)
                => window.KeyBindings.Single(binding =>
                    binding.Gesture is KeyGesture gesture
                    && gesture.Key == key
                    && gesture.KeyModifiers == modifiers);

            // 设置：Ctrl/Cmd+, → OpenSettingsCommand
            KeyBinding settings = FindBinding(Key.OemComma, PrimaryModifier);
            Assert.Same(viewModel.OpenSettingsCommand, settings.Command);

            // 打开目录：Ctrl/Cmd+O → OpenRootFolderCommand
            KeyBinding open = FindBinding(Key.O, PrimaryModifier);
            Assert.Same(viewModel.OpenRootFolderCommand, open.Command);

            // 导出：Ctrl/Cmd+E → ExportCurrentCommand
            KeyBinding export = FindBinding(Key.E, PrimaryModifier);
            Assert.Same(viewModel.ExportCurrentCommand, export.Command);

            // 取消：Esc（无修饰键）
            KeyBinding cancel = FindBinding(Key.Escape, KeyModifiers.None);
            Assert.Same(viewModel.CancelCommand, cancel.Command);

            // 默认：Enter（无修饰键）
            KeyBinding enter = FindBinding(Key.Enter, KeyModifiers.None);
            Assert.Same(viewModel.DefaultCommand, enter.Command);

            // 标准快捷键应有 5 个，避免自定义快捷键泛滥（spec §5.7.3）。
            Assert.Equal(5, window.KeyBindings.Count);
        }
        finally
        {
            window.Close();
        }
    }
}
