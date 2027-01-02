using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace Clio.Desktop;

/// <summary>把水平捲動量轉成位移，讓名稱欄捲動時留在原處。</summary>
public sealed class OffsetConverter : IValueConverter
{
    public static OffsetConverter Instance { get; } = new();

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => new TranslateTransform(value is double offset ? offset : 0, 0);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
