using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace ImgLib.UI.Tests.TestDoubles;

/// <summary>
/// 最小绑定源，只负责提供确定的属性通知，供 Headless 用例验证真实 Avalonia 绑定链路。
/// </summary>
public sealed class BindableText : INotifyPropertyChanged
{
    private string _text = string.Empty;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Text
    {
        get => _text;
        set
        {
            if (_text == value)
                return;

            _text = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Text)));
        }
    }
}
