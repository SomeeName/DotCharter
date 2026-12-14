using System.Collections.Specialized;
using System.ComponentModel;

namespace DotCharter.UI.ViewModels.Editor.Inspector;

/// <summary>
///     Listens to a change event without keeping the listener alive. The source (often a process-wide service) holds
///     only this small proxy, which holds the listener weakly: a listener nobody disposed can still be collected, and
///     the proxy unhooks itself the next time the source raises an event after that.
/// </summary>
internal sealed class WeakChangeSubscription<T> : IDisposable where T : class
{
    private readonly WeakReference<T> _target;
    private readonly Action<T, object?, PropertyChangedEventArgs>? _onProperty;
    private readonly Action<T, object?, NotifyCollectionChangedEventArgs>? _onCollection;
    private INotifyPropertyChanged? _property;
    private INotifyCollectionChanged? _collection;

    private WeakChangeSubscription(T target, Action<T, object?, PropertyChangedEventArgs>? onProperty,
        Action<T, object?, NotifyCollectionChangedEventArgs>? onCollection)
    {
        _target = new WeakReference<T>(target);
        _onProperty = onProperty;
        _onCollection = onCollection;
    }

    /// <summary>Subscribes <paramref name="handler" /> (a static lambda: it must not capture the target) to the source's PropertyChanged.</summary>
    public static WeakChangeSubscription<T> OnProperty(INotifyPropertyChanged source, T target, Action<T, object?, PropertyChangedEventArgs> handler)
    {
        var subscription = new WeakChangeSubscription<T>(target, handler, null) { _property = source };
        source.PropertyChanged += subscription.HandleProperty;
        return subscription;
    }

    /// <summary>Subscribes <paramref name="handler" /> (a static lambda: it must not capture the target) to the source's CollectionChanged.</summary>
    public static WeakChangeSubscription<T> OnCollection(INotifyCollectionChanged source, T target,
        Action<T, object?, NotifyCollectionChangedEventArgs> handler)
    {
        var subscription = new WeakChangeSubscription<T>(target, null, handler) { _collection = source };
        source.CollectionChanged += subscription.HandleCollection;
        return subscription;
    }

    public void Dispose()
    {
        if (_property is { } property) property.PropertyChanged -= HandleProperty;
        if (_collection is { } collection) collection.CollectionChanged -= HandleCollection;
        _property = null;
        _collection = null;
    }

    private void HandleProperty(object? sender, PropertyChangedEventArgs e)
    {
        if (_target.TryGetTarget(out var target)) _onProperty?.Invoke(target, sender, e);
        else Dispose();
    }

    private void HandleCollection(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_target.TryGetTarget(out var target)) _onCollection?.Invoke(target, sender, e);
        else Dispose();
    }
}
