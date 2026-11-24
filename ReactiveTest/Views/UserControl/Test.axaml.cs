using ReactiveUI.Avalonia.Reactive;
using ReactiveTest.ViewModels;

namespace ReactiveTest.Views.UserControl;

/// <summary>
/// 对应 <see cref="TestViewModel"/> 的页面视图。
/// </summary>
public partial class Test : ReactiveUserControl<TestViewModel>
{
    public Test()
    {
        InitializeComponent();
    }
}
