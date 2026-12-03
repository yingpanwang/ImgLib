using Avalonia.Headless.XUnit;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using ImgLib.Tests.TestUtilities;
using ImgLib.UI.Messages;
using ImgLib.UI.ViewModels;

namespace ImgLib.UI.Tests.Compatibility;

/// <summary>
/// B5-06：正确拼写与旧拼写保存命令的运行时等价性回归测试。
/// 旧入口必须保留并与新入口共享同一保存、异常通知与消息广播行为。
/// </summary>
public sealed class SaveWatermarkCommandTests
{
    [AvaloniaFact]
    public void BothSaveCommandsAreExposedAsAsyncCommands()
    {
        var viewModel = new WatermarkSettingsViewModel();

        Assert.IsAssignableFrom<IAsyncRelayCommand>(viewModel.SaveWatermarkSettingsCommand);
        Assert.IsAssignableFrom<IAsyncRelayCommand>(viewModel.SaveWartermarkSettingsCommand);
    }

    [AvaloniaFact]
    public async Task NewAndLegacySaveCommandsProduceEquivalentFilesAndMessages()
    {
        using var legacyDirectory = new TemporaryDirectory();
        using var newDirectory = new TemporaryDirectory();

        string legacyContent = await RunSaveAsync(
            legacyDirectory.RootPath,
            vm => vm.SaveWartermarkSettingsCommand.ExecuteAsync(null));

        string newContent = await RunSaveAsync(
            newDirectory.RootPath,
            vm => vm.SaveWatermarkSettingsCommand.ExecuteAsync(null));

        // 两条入口对相同设置必须产出完全相同的预设内容。
        Assert.Equal(legacyContent, newContent);
    }

    private static async Task<string> RunSaveAsync(
        string directory,
        Func<WatermarkSettingsViewModel, Task> save)
    {
        var recorder = new SaveMessageRecorder();
        WeakReferenceMessenger.Default.Register<SettingsFileSavedMessage>(
            recorder,
            static (recipient, message) => ((SaveMessageRecorder)recipient).Paths.Add(message.FilePath));

        try
        {
            var viewModel = new WatermarkSettingsViewModel { PresetsDirectoryOverride = directory };
            await save(viewModel);
        }
        finally
        {
            WeakReferenceMessenger.Default.Unregister<SettingsFileSavedMessage>(recorder);
        }

        // 每次保存恰好广播一条消息，且落在目标目录内、文件真实生成。
        Assert.Single(recorder.Paths);
        string savedPath = recorder.Paths[0];
        Assert.Equal(
            Path.GetFullPath(directory),
            Path.GetFullPath(Path.GetDirectoryName(savedPath)!));
        Assert.True(File.Exists(savedPath), $"保存命令未生成预设文件：{savedPath}");

        return await File.ReadAllTextAsync(savedPath);
    }

    private sealed class SaveMessageRecorder
    {
        public List<string> Paths { get; } = new();
    }
}
