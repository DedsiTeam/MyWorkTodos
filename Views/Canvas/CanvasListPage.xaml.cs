using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace MyWorkTodos;

public sealed partial class CanvasListPage : Page
{
    private CanvasRepository? _repository;
    private List<CanvasDocument> _documents = [];
    private CanvasRepository Repository => _repository ??= new();

    public CanvasListPage()
    {
        InitializeComponent();
        Refresh();
    }

    private void Refresh(Action? change = null)
    {
        try
        {
            change?.Invoke();
            _documents = Repository.GetAll();
            ErrorBar.IsOpen = false;
            Filter();
        }
        catch (Exception ex)
        {
            ErrorBar.Message = ex.Message;
            ErrorBar.IsOpen = true;
        }
    }

    private void OnSearch(object sender, TextChangedEventArgs e) => Filter();

    private void Filter()
    {
        var query = Search.Text.Trim();
        var results = query.Length == 0 ? _documents : _documents.Where(d =>
            d.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            d.Description.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
        Cards.ItemsSource = results;
        CountLabel.Text = results.Count.ToString();
        Empty.Visibility = results.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        EmptyIcon.Glyph = query.Length == 0 ? "\uECAA" : "\uE721";
        EmptyTitle.Text = query.Length == 0 ? "还没有画布" : "没有找到匹配的画布";
        EmptyAction.Content = query.Length == 0 ? "创建第一张画布" : "清除搜索";
        Scroller.ChangeView(null, 0, null, true);
    }

    private void OnEmptyAction(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(Search.Text)) OnCreate(sender, e);
        else Search.Text = "";
    }

    private async void OnCreate(object sender, RoutedEventArgs e) => await EditAsync(null);

    private async void OnEdit(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: CanvasDocument document })
            await EditAsync(document);
    }

    private async Task EditAsync(CanvasDocument? document)
    {
        var title = new TextBox
        {
            Header = "画布名称", PlaceholderText = "输入名称", MaxLength = 80,
            Text = document?.Title ?? ""
        };
        var description = new TextBox
        {
            Header = "描述（可选）", PlaceholderText = "记录画布的用途或想法", MaxLength = 500,
            Text = document?.Description ?? "", AcceptsReturn = true, Height = 140,
            TextWrapping = TextWrapping.Wrap
        };
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, RequestedTheme = ActualTheme,
            Title = document is null ? "新建画布" : "修改画布",
            Content = new StackPanel { Spacing = 16, Children = { title, description } },
            PrimaryButtonText = document is null ? "创建" : "保存",
            CloseButtonText = "取消", IsPrimaryButtonEnabled = document is not null,
            DefaultButton = ContentDialogButton.Primary
        };
        title.TextChanged += (_, _) => dialog.IsPrimaryButtonEnabled = !string.IsNullOrWhiteSpace(title.Text);
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        Refresh(() =>
        {
            Repository.Save(document?.Id, title.Text, description.Text);
            Search.Text = "";
        });
    }

    private async void OnDelete(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: CanvasDocument document }) return;
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot, RequestedTheme = ActualTheme,
            Title = "删除画布？", Content = $"确定删除“{document.Title}”吗？删除后无法恢复。",
            PrimaryButtonText = "删除", CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close
        };
        if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            Refresh(() => Repository.Delete(document.Id));
    }

    private void OnOpen(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: CanvasDocument document }) return;
        try
        {
            EditorHost.Content = new CanvasEditor(Repository, document, OnBack);
            Library.Visibility = Visibility.Collapsed;
            EditorHost.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            ErrorBar.Message = ex.Message;
            ErrorBar.IsOpen = true;
        }
    }

    private void OnBack()
    {
        EditorHost.Visibility = Visibility.Collapsed;
        EditorHost.Content = null;
        Library.Visibility = Visibility.Visible;
        Refresh();
    }
}
