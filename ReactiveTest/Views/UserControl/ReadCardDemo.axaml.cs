using ReactiveUI.Avalonia.Reactive;
using ReactiveTest.ViewModels;

namespace ReactiveTest.Views.UserControl;

/// <summary>
/// 对应 <see cref="ReadCardDemoViewModel"/> 的页面视图。
/// 继承 <see cref="ReactiveUserControl{TViewModel}"/> 后即实现 <c>IViewFor&lt;ReadCardDemoViewModel&gt;</c>，
/// Sextant 的 <c>NavigationView</c> 便可通过视图定位器找到它。
/// </summary>
public partial class ReadCardDemo : ReactiveUserControl<ReadCardDemoViewModel>
{
    public ReadCardDemo()
    {
        InitializeComponent();
    }
}
