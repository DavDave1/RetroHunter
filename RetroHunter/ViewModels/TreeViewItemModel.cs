using System;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using RetroHunter.Services;

namespace RetroHunter.ViewModels;

public partial class TreeViewItemModel : ViewModelBase
{
    private static readonly ConcurrentDictionary<string, Bitmap> ResourceBitmapCache = new();

    [ObservableProperty] private ObservableCollection<TreeViewItemModel> _children = [];

    [ObservableProperty] private bool _isChecked = true;

    [ObservableProperty] private string _title = string.Empty;

    protected TreeViewItemModel(IImageLoader? imageLoader = null)
    {
        ImageLoader = imageLoader;
    }

    protected IImageLoader? ImageLoader { get; }

    public virtual string IconSrc => "";

    public Bitmap? Icon => HasIcon ? GetCachedResourceBitmap(IconSrc, ImageLoader) : null;

    public bool HasIcon => IconSrc != string.Empty;

    protected virtual bool CanShowDetails => false;
    protected virtual bool CanCompress => false;

    internal static Bitmap? GetCachedResourceBitmap(string resourceUri, IImageLoader? imageLoader = null)
    {
        if (Application.Current == null || imageLoader == null)
            return null;

        return ResourceBitmapCache.GetOrAdd(resourceUri,
            uri => imageLoader.LoadFromResource(new Uri(uri)));
    }

    internal static void RunOnUIThread(Action action)
    {
        if (Application.Current == null || Dispatcher.UIThread.CheckAccess())
        {
            action();
            return;
        }

        Dispatcher.UIThread.Post(action);
    }

    internal static Task RunOnUIThreadAsync(Action action)
    {
        if (Application.Current == null || Dispatcher.UIThread.CheckAccess())
        {
            action();
            return Task.CompletedTask;
        }

        return Dispatcher.UIThread.InvokeAsync(action).GetTask();
    }

    partial void OnIsCheckedChanged(bool value)
    {
        foreach (var item in Children)
        {
            item.IsChecked = value;
            item.OnItemChecked(value);
        }
    }

    protected virtual void OnItemChecked(bool value)
    {
    }
}
