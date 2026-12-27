using System.Globalization;
using System.Windows.Data;

namespace VolumeDeck.App;

public sealed class HiddenDrawerWidthConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values[0] is not double available || values[1] is not double channelWidth || values[2] is not int count)
            return 0d;

        // Match the channel spacing and keep room for both scrollable strips at narrow widths.
        var desired = count == 0 ? 168 : 9 + count * (channelWidth + 10);
        return Math.Min(desired, available * 0.55);
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
