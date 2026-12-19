using System.Windows;
using Wpf.Ui;

namespace AmbilightControl.Services;

/// <summary>
/// 页面工厂：WPF-UI 的 NavigationView 通过 IPageService 创建页面。
/// 统一在这里注入各页面的 ViewModel。
/// </summary>
public sealed class PageService : IPageService
{
    private readonly Dictionary<Type, Func<FrameworkElement>> _factories = new();

    public void Register<T>(Func<T> factory) where T : FrameworkElement
    {
        _factories[typeof(T)] = factory;
    }

    public T GetPage<T>() where T : class => (T)(object)GetPage(typeof(T));

    public FrameworkElement GetPage(Type pageType)
    {
        if (_factories.TryGetValue(pageType, out var factory))
        {
            return factory();
        }

        return Activator.CreateInstance(pageType) as FrameworkElement
               ?? throw new InvalidOperationException($"无法创建页面：{pageType.FullName}");
    }
}
