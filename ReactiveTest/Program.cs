using System;
using Avalonia;
using DryIoc;
using ReactiveTest.ViewModels;
using ReactiveUI.Avalonia.Reactive;
using ReactiveUI.Avalonia.Reactive.Splat;

namespace ReactiveTest;

internal sealed class Program
{
    [STAThread]
    public static void Main(string[] args) => BuildAvaloniaApp()
        .StartWithClassicDesktopLifetime(args);

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace()
            .UseReactiveUIWithDryIoc(
                container =>
                {
                    // 外壳视图模型由容器解析；页面视图模型由 Sextant 的注册负责。
                    container.Register<MainViewModel>(Reuse.Singleton);
                },
                withReactiveUIBuilder: _ => { })
            .UseReactiveUI(_ => { });
}
