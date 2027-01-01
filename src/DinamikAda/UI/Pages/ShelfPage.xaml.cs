using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using DinamikAda.Core;
using DinamikAda.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using Clipboard = System.Windows.Clipboard;
using DataObject = System.Windows.DataObject;

namespace DinamikAda.UI.Pages;

public partial class ShelfPage : UserControl, IIslandPage
{
    private readonly IslandController _c;
    private readonly ExpandedView _owner;
    private Point? _pressedAt;
    private bool _sharing;

    public ShelfPage(IslandController controller, ExpandedView owner)
    {
        _c = controller;
        _owner = owner;
        InitializeComponent();
        List.ItemsSource = _c.Shelf.Items;
        ClearAll.Click += (_, _) => _c.Shelf.Clear();
        Share.Click += (_, _) => ShareAll();
        Copy.Click += (_, _) => Safe.Run("Panoya kopyalama", () =>
        {
            var files = new StringCollection();
            files.AddRange([.. _c.Shelf.Items.Where(i => i.Exists).Select(i => i.Path)]);
            if (files.Count > 0) Clipboard.SetFileDropList(files);
        });
        Update();
    }

    public Size IslandSize => new(480, _c.Shelf.Items.Count > 5 ? 300 : 212);

    public void Enter()
    {
        _c.Shelf.Changed += Update;
        Update();
    }

    public void Leave() => _c.Shelf.Changed -= Update;

    private void Update()
    {
        var count = _c.Shelf.Items.Count;
        Empty.Visibility = count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Scroller.Visibility = Actions.Visibility = count == 0 ? Visibility.Collapsed : Visibility.Visible;
        Count.Text = Loc.T($"{count} öğe", count == 1 ? "1 item" : $"{count} items");
        _owner.Resize();
    }

    private static ShelfItem? Item(object sender) => (sender as FrameworkElement)?.DataContext as ShelfItem;

    private void OnItemDown(object sender, MouseButtonEventArgs e) => _pressedAt = e.GetPosition(this);

    private void OnItemUp(object sender, MouseButtonEventArgs e)
    {
        if (_pressedAt is null || Item(sender) is not { } item) return;
        _pressedAt = null;
        if (item.Exists) Shell.Open(item.Path);
        else _c.Shelf.Remove(item);
    }

    private void OnItemMove(object sender, MouseEventArgs e)
    {
        if (_pressedAt is not { } start || e.LeftButton != MouseButtonState.Pressed || Item(sender) is not { } item) return;
        var moved = e.GetPosition(this) - start;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _pressedAt = null;
        if (!item.Exists)
        {
            _c.Shelf.Remove(item);
            return;
        }

        _owner.DraggingOut = true;
        try
        {
            var data = new DataObject(DataFormats.FileDrop, new[] { item.Path });
            var result = DragDrop.DoDragDrop((DependencyObject)sender, data,
                DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
            // Taşınan dosya artık eski yerinde değildir, ayar ne olursa olsun raftan çıkar.
            if (result != DragDropEffects.None && (_c.Settings.ShelfRemoveAfterDrag || !item.Exists)) _c.Shelf.Remove(item);
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            Log.Error("Raftan sürükleme", ex);
        }
        finally
        {
            _owner.DraggingOut = false;
        }
    }

    private void OnRemove(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (Item(sender) is { } item) _c.Shelf.Remove(item);
    }

    /// <summary>Windows paylaşım penceresi; Yakın Paylaşım da burada çıkar.</summary>
    private void ShareAll()
    {
        if (_sharing || PresentationSource.FromVisual(this) is not HwndSource source) return;
        _sharing = true;
        Safe.Forget("Paylaşım", async () =>
        {
            try
            {
                var items = new List<IStorageItem>();
                foreach (var item in _c.Shelf.Items.Where(i => i.Exists).ToList())
                    items.Add(item.IsFolder
                        ? await StorageFolder.GetFolderFromPathAsync(item.Path)
                        : await StorageFile.GetFileFromPathAsync(item.Path));
                if (items.Count == 0) return;

                var manager = DataTransferManagerInterop.GetForWindow(source.Handle);
                void OnRequested(DataTransferManager sender, DataRequestedEventArgs args)
                {
                    manager.DataRequested -= OnRequested;
                    args.Request.Data.Properties.Title = Loc.T("Dosya rafı", "File shelf");
                    args.Request.Data.SetStorageItems(items);
                }

                manager.DataRequested += OnRequested;
                DataTransferManagerInterop.ShowShareUIForWindow(source.Handle);
            }
            finally
            {
                _sharing = false;
            }
        });
    }
}
