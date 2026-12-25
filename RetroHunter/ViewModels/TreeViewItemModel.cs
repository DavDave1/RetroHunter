using System;
using System.Collections.ObjectModel;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using RetroHunter.Utils;

namespace RetroHunter.ViewModels;

public partial class TreeViewItemModel : ViewModelBase
{
    [ObservableProperty] private ObservableCollection<TreeViewItemModel> _children = [];

    [ObservableProperty] private bool _isChecked = true;

    [ObservableProperty] private string _title = string.Empty;

    protected virtual string IconSrc => "";

    public Bitmap? Icon => HasIcon ? ImageHelper.LoadFromResource(new Uri(IconSrc)) : null;

    public bool HasIcon => IconSrc != string.Empty;

    protected virtual bool CanShowDetails => false;
    protected virtual bool CanCompress => false;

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