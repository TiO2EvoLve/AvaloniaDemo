using System;
using System.Reactive;
using System.Reactive.Linq;
using ReactiveUI.Reactive;
using Sextant;

namespace ReactiveTest.ViewModels;

/// <summary>
/// 主窗口（外壳）的视图模型。
/// 页面切换不再由 DataTemplate + <c>CurrentPage</c> 完成，而是全部交给
/// Sextant 的 <see cref="IViewStackService"/>。
/// </summary>
public sealed class MainViewModel : ViewModelBase
{
    private readonly IViewStackService _viewStack;

    public MainViewModel(IViewStackService viewStack)
    {
        _viewStack = viewStack;

        // 导航栈里还有上一页时，返回/回首页才有意义。
        var canGoBack = viewStack.PageStack
            .Select(static stack => stack.Count > 1)
            .ObserveOn(RxSchedulers.MainThreadScheduler);

        NavigateCommand = ReactiveCommand.CreateFromObservable<string, Unit>(
            Navigate,
            outputScheduler: RxSchedulers.MainThreadScheduler);

        GoBackCommand = ReactiveCommand.CreateFromObservable(
            () => _viewStack.PopPage(),
            canGoBack,
            RxSchedulers.MainThreadScheduler);

        GoHomeCommand = ReactiveCommand.CreateFromObservable(
            () => _viewStack.PopToRootPage(),
            canGoBack,
            RxSchedulers.MainThreadScheduler);
    }

    /// <summary>Gets the command that pushes the page identified by the parameter.</summary>
    public ReactiveCommand<string, Unit> NavigateCommand { get; }

    /// <summary>Gets the command that pops the top page off the navigation stack.</summary>
    public ReactiveCommand<Unit, Unit> GoBackCommand { get; }

    /// <summary>Gets the command that pops every page except the first one.</summary>
    public ReactiveCommand<Unit, Unit> GoHomeCommand { get; }

    private IObservable<Unit> Navigate(string? page) => page switch
    {
        "readcard" => PushIfNotOnTop<ReadCardDemoViewModel>(),
        "test" => PushIfNotOnTop<TestViewModel>(),
        _ => Observable.Return(Unit.Default),
    };

    /// <summary>
    /// 按 Sextant 的方式压栈一个页面；如果该页面已经在栈顶，就不再重复压入。
    /// </summary>
    private IObservable<Unit> PushIfNotOnTop<TViewModel>()
        where TViewModel : IViewModel
        => _viewStack.PageStack
            .Select(static stack => stack.Count > 0 && stack[stack.Count - 1] is TViewModel)
            .Take(1)
            .SelectMany(isOnTop => isOnTop
                ? Observable.Return(Unit.Default)
                : _viewStack.PushPage<TViewModel>());
}
