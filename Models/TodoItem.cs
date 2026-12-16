using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Microsoft.UI.Xaml.Media;

namespace MyWorkTodos;

public enum Priority
{
    Low = 0,
    Normal = 1,
    High = 2
}

public enum TodoStatus
{
    Pending = 0,
    InProgress = 1,
    Done = 2
}

public class TodoItem : INotifyPropertyChanged
{
    private string _title = "";
    private TodoStatus _status = TodoStatus.Pending;
    private Priority _priority = Priority.Normal;
    private DateTime? _dueDate;

    /// <summary>事项 ID：ULID（26 位，按创建时间可排序）。</summary>
    public string Id { get; set; } = Ulid.NewUlid().ToString();

    public string Title
    {
        get => _title;
        set => Set(ref _title, value);
    }

    public TodoStatus Status
    {
        get => _status;
        set
        {
            if (_status == value) return;
            var wasDone = _status == TodoStatus.Done;
            _status = value;
            Raise(nameof(Status));
            if (wasDone != (_status == TodoStatus.Done))
                Raise(nameof(IsDone));
        }
    }

    public bool IsDone
    {
        get => _status == TodoStatus.Done;
        set => Status = value ? TodoStatus.Done : TodoStatus.Pending;
    }

    public Priority Priority
    {
        get => _priority;
        set => Set(ref _priority, value);
    }

    public DateTime CreatedAt { get; set; } = DateTime.Now;

    public DateTime? DueDate
    {
        get => _dueDate;
        set => Set(ref _dueDate, value);
    }

    public DateTime? CompletedAt { get; set; }

    // ---------- 富文本内容 ----------

    private string _content = "";
    private string _contentText = "";
    private ImageSource? _thumbnail;
    private bool _thumbnailLoaded;
    private int? _imageCount;

    /// <summary>富文本正文（RTF，可内嵌图片）。</summary>
    public string Content
    {
        get => _content;
        set
        {
            if (_content == value) return;
            _content = value;
            _thumbnail = null;
            _thumbnailLoaded = false;
            _imageCount = null;
            Raise(nameof(Content));
            Raise(nameof(Thumbnail));
            Raise(nameof(HasThumbnail));
            Raise(nameof(ImageCount));
        }
    }

    /// <summary>正文的完整纯文本（不含图片），供搜索和 MCP 读取。</summary>
    public string ContentText
    {
        get => _contentText;
        set
        {
            if (_contentText == value) return;
            _contentText = value;
            Raise(nameof(ContentText));
            Raise(nameof(Preview));
        }
    }

    /// <summary>列表中显示的正文摘要（单行化、截断到 200 字）。</summary>
    public string Preview
    {
        get
        {
            var s = Regex.Replace(_contentText, @"\s+", " ").Trim();
            return s.Length > 200 ? s[..200] : s;
        }
    }

    /// <summary>正文中第一张图片的缩略图（延迟生成，需在 UI 线程访问）。</summary>
    public ImageSource? Thumbnail
    {
        get
        {
            if (!_thumbnailLoaded)
            {
                _thumbnailLoaded = true;
                _thumbnail = RtfImages.CreateThumbnail(_content);
            }
            return _thumbnail;
        }
    }

    public bool HasThumbnail => Thumbnail is not null;

    public int ImageCount => _imageCount ??= RtfImages.Count(_content);

    private bool _isSelected;
    private bool _isPointerOver;

    /// <summary>列表中是否为当前选中卡片。</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }

    /// <summary>指针是否悬停在卡片上。</summary>
    public bool IsPointerOver
    {
        get => _isPointerOver;
        set => Set(ref _isPointerOver, value);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Raise(string name) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
