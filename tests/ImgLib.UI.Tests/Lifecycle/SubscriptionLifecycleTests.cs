using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.PanAndZoom;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.Messaging;
using ImgLib.UI;
using ImgLib.UI.Behaviors;
using ImgLib.UI.Messages;
using ImgLib.UI.Models;
using ImgLib.UI.Tests.TestDoubles;
using ImgLib.UI.Tests.TestUtilities;
using ImgLib.UI.ViewModels;
using ImgLib.UI.Views;
using Microsoft.Extensions.DependencyInjection;

namespace ImgLib.UI.Tests.Lifecycle;

/// <summary>
/// B3-07 订阅释放矩阵的 Headless 生命周期测试：订阅句柄与 attach/detach、DataContext 与窗口关闭、
/// Messenger 注销、重复 Dispose 和百次创建关闭都成对释放，旧对象不再被回调或保留。
/// </summary>
public sealed class SubscriptionLifecycleTests
{
    [AvaloniaFact]
    public void BehaviorDetachReleasesSubscriptionAndReattachResubscribes()
    {
        TestResourcePalette.Ensure();

        var behavior = new ResetOnSourceChangedBehavior();
        var zoomBorder = new ZoomBorder();

        behavior.Attach(zoomBorder);
        Assert.True(behavior.HasActiveSubscription);

        // 订阅建立时可能收到一次当前值；以显式设置源属性后的增量为准。
        int afterAttach = behavior.CallbackCount;
        behavior.Source = new object();
        Assert.Equal(afterAttach + 1, behavior.CallbackCount);

        // detach 后保存的订阅句柄必须释放并置空。
        behavior.Detach();
        Assert.False(behavior.HasActiveSubscription);

        // 已退订：后续源变化不再触发回调。
        int afterDetach = behavior.CallbackCount;
        behavior.Source = new object();
        Assert.Equal(afterDetach, behavior.CallbackCount);

        // 重新 attach 只建立一份新订阅，事件仍然只增量触发一次。
        behavior.Attach(zoomBorder);
        Assert.True(behavior.HasActiveSubscription);
        int afterReattach = behavior.CallbackCount;
        behavior.Source = new object();
        Assert.Equal(afterReattach + 1, behavior.CallbackCount);

        // 重复 detach 安全。
        behavior.Detach();
        behavior.Detach();
        Assert.False(behavior.HasActiveSubscription);
    }

    [AvaloniaFact]
    public void HundredCreateAttachDetachCyclesKeepSingleActiveSubscription()
    {
        TestResourcePalette.Ensure();

        for (int i = 0; i < 100; i++)
        {
            var behavior = new ResetOnSourceChangedBehavior();
            var zoomBorder = new ZoomBorder();

            behavior.Attach(zoomBorder);
            Assert.True(behavior.HasActiveSubscription);
            int afterAttach = behavior.CallbackCount;
            behavior.Source = new object();
            Assert.Equal(afterAttach + 1, behavior.CallbackCount);

            behavior.Detach();
            Assert.False(behavior.HasActiveSubscription);

            // 已关闭对象不再回调。
            int afterDetach = behavior.CallbackCount;
            behavior.Source = new object();
            Assert.Equal(afterDetach, behavior.CallbackCount);
        }
    }

    [AvaloniaFact]
    public void WatermarkSettingsViewDataContextSwapDetachesOldViewModel()
    {
        TestResourcePalette.Ensure();

        var view = new WatermarkSettingsView();
        var first = new WatermarkSettingsViewModel();
        try
        {
            view.DataContext = first;
            Assert.Equal(1, view.MenuBuildCount);

            // 当前订阅有效：属性变化会重建菜单。
            first.ResetExifMenuSnapshot();
            Assert.Equal(2, view.MenuBuildCount);

            // DataContext 替换后旧 VM 应退订。
            view.DataContext = null;
            first.ResetExifMenuSnapshot();
            Assert.Equal(2, view.MenuBuildCount);

            // 重新设置 DataContext 可重新订阅并构建菜单。
            view.DataContext = first;
            Assert.Equal(3, view.MenuBuildCount);
        }
        finally
        {
            view.DataContext = null;
            first.Dispose();
        }
    }

    [AvaloniaFact]
    public void WatermarkSettingsViewDetachFromVisualTreeReleasesSubscription()
    {
        TestResourcePalette.Ensure();

        var view = new WatermarkSettingsView();
        var viewModel = new WatermarkSettingsViewModel();
        var window = new Window { Content = view, DataContext = viewModel };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            int builds = view.MenuBuildCount;
            viewModel.ResetExifMenuSnapshot();
            Assert.True(view.MenuBuildCount > builds);

            // 从可视树移除后应退订，不再响应属性变化。
            window.Content = null;
            Dispatcher.UIThread.RunJobs();
            int afterDetach = view.MenuBuildCount;
            viewModel.ResetExifMenuSnapshot();
            Assert.Equal(afterDetach, view.MenuBuildCount);
        }
        finally
        {
            window.Close();
            viewModel.Dispose();
        }
    }

    [AvaloniaFact]
    public void WatermarkDesignViewResetsOneShotLayoutStateOnDetach()
    {
        TestResourcePalette.Ensure();

        var design = PreviewTestFactory.CreateDesignViewModel();
        var view = new WatermarkDesignView { DataContext = design };
        var window = new Window { Content = view, Width = 480, Height = 360 };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();

            // 首次布局后应完成一次性定位。
            WaitUntil(() => !view.IsInitialPositionPending);

            // 重新定位并确认处于“已设置”状态。
            view.ResetHistogramPosition();
            Assert.False(view.IsInitialPositionPending);

            // 离开可视树应复位一次性状态，保证再次附加时可以重新订阅并定位。
            window.Content = null;
            Dispatcher.UIThread.RunJobs();
            Assert.True(view.IsInitialPositionPending);

            // 再次附加后应重新变为可订阅状态且不抛异常。
            window.Content = view;
            Dispatcher.UIThread.RunJobs();
            WaitUntil(() => !view.IsInitialPositionPending);
        }
        finally
        {
            window.Close();
            design.WatermarkSettingsViewModel.Dispose();
            design.WatermarkSettingListViewModel.Dispose();
            design.Dispose();
        }
    }

    [AvaloniaFact]
    public void ExportDialogViewModelDisposeIsIdempotentAndClearsItems()
    {
        var viewModel = new ExportDialogViewModel();
        viewModel.Initialize(["photo1.jpg", "photo2.png"]);

        Assert.Equal(2, viewModel.TotalCount);
        Assert.Equal(2, viewModel.Items.Count);

        viewModel.Dispose();

        Assert.Empty(viewModel.Items);
        Assert.Equal(0, viewModel.TotalCount);
        Assert.Equal(0, viewModel.SelectedCount);
        Assert.Equal(string.Empty, viewModel.StatusText);

        // 重复释放安全。
        viewModel.Dispose();
        Assert.Empty(viewModel.Items);
    }

    [AvaloniaFact]
    public void ExportDialogClosedSharesIdempotentDisposeWithCaller()
    {
        TestResourcePalette.Ensure();

        var viewModel = new ExportDialogViewModel();
        viewModel.Initialize(["photo1.jpg"]);
        var dialog = new ExportDialog { DataContext = viewModel };

        // 模拟 Closed 事件入口；与调用方 finally 共用的同一个 Dispose 必须幂等。
        InvokePrivateHandler(dialog, "OnClosed");
        Assert.Empty(viewModel.Items);

        viewModel.Dispose();
        Assert.Empty(viewModel.Items);
    }

    [AvaloniaFact]
    public void MainWindowDataContextAndClosedReleaseViewModelPropertySubscription()
    {
        TestResourcePalette.Ensure();

        using ServiceProvider provider = new ServiceCollection().BuildServiceProvider();
        var viewModel = new MainWindowViewModel(
            null!,
            provider,
            null!,
            null!,
            new ExportProgressViewModel(),
            null!,
            null!,
            null!);

        var window = new MainWindow { DataContext = viewModel };
        try
        {
            var border = window.FindControl<Border>("ImageListBorder");
            Assert.NotNull(border);
            Assert.True(border!.IsVisible);

            // 当前订阅有效。
            viewModel.IsImageListVisible = false;
            Assert.False(border.IsVisible);

            // DataContext 替换后旧 VM 退订。
            window.DataContext = null;
            viewModel.IsImageListVisible = true;
            Assert.False(border.IsVisible);

            // 重新附加可重新订阅并初始同步。
            window.DataContext = viewModel;
            Assert.True(border.IsVisible);

            // Closed 入口再退订一次（幂等），之后属性变化不再影响布局。
            InvokePrivateHandler(window, "OnClosed");
            viewModel.IsImageListVisible = false;
            Assert.True(border.IsVisible);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void MessengerRegistrationsAreUnregisteredOnDispose()
    {
        var settings = new WatermarkSettingsViewModel();
        Assert.True(WeakReferenceMessenger.Default.IsRegistered<LoadWatermarkSettingsMessage>(settings));
        settings.Dispose();
        Assert.False(WeakReferenceMessenger.Default.IsRegistered<LoadWatermarkSettingsMessage>(settings));

        var list = new WatermarkSettingListViewModel();
        Assert.True(WeakReferenceMessenger.Default.IsRegistered<SettingsFileSavedMessage>(list));
        list.Dispose();
        Assert.False(WeakReferenceMessenger.Default.IsRegistered<SettingsFileSavedMessage>(list));

        var design = PreviewTestFactory.CreateDesignViewModel();
        Assert.True(WeakReferenceMessenger.Default.IsRegistered<PreviewRequestedMessage>(design));
        design.Dispose();
        Assert.False(WeakReferenceMessenger.Default.IsRegistered<PreviewRequestedMessage>(design));
        design.WatermarkSettingsViewModel.Dispose();
        design.WatermarkSettingListViewModel.Dispose();
    }

    [AvaloniaFact]
    public void HundredSettingsViewModelLifecyclesDoNotRetainSubscriptions()
    {
        for (int i = 0; i < 100; i++)
        {
            var viewModel = new WatermarkSettingsViewModel();
            Assert.True(WeakReferenceMessenger.Default.IsRegistered<LoadWatermarkSettingsMessage>(viewModel));

            viewModel.Dispose();
            Assert.False(WeakReferenceMessenger.Default.IsRegistered<LoadWatermarkSettingsMessage>(viewModel));

            // 已释放实例不再响应加载消息。
            WatermarkSettings original = viewModel.Settings;
            WeakReferenceMessenger.Default.Send(new LoadWatermarkSettingsMessage(new WatermarkSettings()));
            Assert.Same(original, viewModel.Settings);
        }
    }

    private static void InvokePrivateHandler(object target, string methodName)
    {
        // 指定参数类型以区分基类 Window 中同名的 OnClosed(EventArgs)。
        MethodInfo handler = target.GetType().GetMethod(
            methodName,
            BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null,
            types: [typeof(object), typeof(EventArgs)],
            modifiers: null)
            ?? throw new InvalidOperationException($"未找到事件处理器 {methodName}。");
        handler.Invoke(target, [null, EventArgs.Empty]);
    }

    private static void WaitUntil(Func<bool> predicate)
    {
        DateTime deadline = DateTime.UtcNow + UiTestDefaults.Timeout;
        while (DateTime.UtcNow < deadline)
        {
            Dispatcher.UIThread.RunJobs();
            if (predicate())
                return;

            // 仅在等待布局/动画推进时空转少量时间；超时上限由 UiTestDefaults 保证不会挂死。
            Thread.Sleep(10);
        }

        Dispatcher.UIThread.RunJobs();
        Assert.True(predicate(), "等待布局状态超时。");
    }
}
