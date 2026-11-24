using Avalonia.Controls;

namespace ReactiveTest.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
    }

    /// <summary>
    /// 创建主窗口，并把 Sextant 的 <c>NavigationView</c> 放入外壳的导航区域。
    /// </summary>
    /// <param name="navigationView">由依赖注入容器注册的导航视图。</param>
    public MainWindow(Control? navigationView) : this()
    {
        NavigationHost.Content = navigationView;
    }
}
