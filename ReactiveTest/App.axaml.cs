using System;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using ReactiveTest.ViewModels;
using ReactiveTest.Views;
using ReactiveTest.Views.UserControl;
using ReactiveUI.Binding.Reactive;
using Sextant;
using Sextant.Avalonia;
using Splat;

namespace ReactiveTest;

public partial class App : Application
{
    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
#if DEBUG
        this.AttachDeveloperTools();
#endif
    }

    public override void OnFrameworkInitializationCompleted()
    {
        // Sextant 的 NavigationView 通过 ReactiveUI 的 IViewLocator 解析页面视图，
        // 如果容器里还没有注册定位器，就补一个默认实现（它回落到 Splat 里的 IViewFor<T> 注册）。
        if (AppLocator.Current.GetService<IViewLocator>() is null)
        {
            AppLocator.CurrentMutable.RegisterConstant<IViewLocator>(new DefaultViewLocator());
        }

        // 1. 注册 Sextant 的导航视图（同时注册 IViewStackService）。
        var navigationView = new NavigationView();
        AppLocator.CurrentMutable.RegisterNavigationView(() => navigationView);

        // 2. 注册「视图模型 -> 视图」的对应关系，这就是 Sextant 的视图导航约定。
        AppLocator.CurrentMutable
            .RegisterViewForNavigation<ReadCardDemo, ReadCardDemoViewModel>(
                () => new ReadCardDemo(),
                () => new ReadCardDemoViewModel())
            .RegisterViewForNavigation<Test, TestViewModel>(
                () => new Test(),
                () => new TestViewModel());

        // 3. 从容器里取出导航服务和外壳视图模型。
        var viewStack = AppLocator.Current.GetService<IViewStackService>()
            ?? throw new InvalidOperationException("Sextant 的 IViewStackService 未注册。");
        var mainViewModel = AppLocator.Current.GetService<MainViewModel>()
            ?? throw new InvalidOperationException("MainViewModel 未注册。");

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.MainWindow = new MainWindow(navigationView)
            {
                DataContext = mainViewModel,
            };
        }

        // 4. 通过导航服务压入第一个页面，而不是直接给 ContentControl 赋值。
        viewStack.PushPage<ReadCardDemoViewModel>(null, resetStack: true, animate: false).Subscribe();

        base.OnFrameworkInitializationCompleted();
    }
}
