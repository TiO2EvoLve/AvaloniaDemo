using ReactiveUI.Reactive;
using Sextant;

namespace ReactiveTest.ViewModels;

/// <summary>
/// 所有视图模型的基类。
/// 实现 <see cref="IViewModel"/> 后，该类即可被 Sextant 的 <c>IViewStackService</c> 导航。
/// </summary>
public abstract class ViewModelBase : ReactiveObject, IViewModel
{
    /// <inheritdoc />
    public virtual string? Id => GetType().Name;
}
