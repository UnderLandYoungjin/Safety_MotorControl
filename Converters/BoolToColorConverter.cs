using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace Safety_MotorControl.Converters
{
    public class BoolToColorConverter : IValueConverter
    {
        public object Convert(object value, Type t, object p, CultureInfo c) =>
            value is bool b && b
                ? new SolidColorBrush((Color)ColorConverter.ConvertFromString("#A6E3A1"))
                : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F38BA8"));
        public object ConvertBack(object v, Type t, object p, CultureInfo c) =>
            throw new NotSupportedException();
    }

    public class StateToColorConverter : IValueConverter
    {
        public object Convert(object value, Type t, object p, CultureInfo c)
        {
            if (value is Models.InverterState s)
                return s switch
                {
                    Models.InverterState.RunningForward =>
                        new SolidColorBrush((Color)ColorConverter.ConvertFromString("#A6E3A1")),
                    Models.InverterState.RunningReverse =>
                        new SolidColorBrush((Color)ColorConverter.ConvertFromString("#89B4FA")),
                    Models.InverterState.Stopped =>
                        new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F9E2AF")),
                    Models.InverterState.Error =>
                        new SolidColorBrush((Color)ColorConverter.ConvertFromString("#F38BA8")),
                    _ => new SolidColorBrush((Color)ColorConverter.ConvertFromString("#6C7086"))
                };
            return new SolidColorBrush((Color)ColorConverter.ConvertFromString("#6C7086"));
        }
        public object ConvertBack(object v, Type t, object p, CultureInfo c) =>
            throw new NotSupportedException();
    }

    public class FrequencyToWidthConverter : IMultiValueConverter
    {
        public object Convert(object[] values, Type t, object p, CultureInfo c)
        {
            if (values.Length == 2 && values[0] is double freq
                                   && values[1] is double w && w > 0)
                return Math.Clamp(freq / 60.0, 0, 1) * w;
            return 0.0;
        }
        public object[] ConvertBack(object v, Type[] t, object p, CultureInfo c) =>
            throw new NotSupportedException();
    }

    public class ValueToAngleConverter : IValueConverter
    {
        public object Convert(object value, Type t, object parameter, CultureInfo c)
        {
            double val = value is double d ? d : 0;
            double max = 60;
            if (parameter is string s && double.TryParse(s, out double m)) max = m;
            double ratio = Math.Clamp(val / max, 0, 1);
            return ratio * 270.0;
        }
        public object ConvertBack(object v, Type t, object p, CultureInfo c) =>
            throw new NotSupportedException();
    }

    public class ValueToStrokeDashConverter : IValueConverter
    {
        public object Convert(object value, Type t, object parameter, CultureInfo c)
        {
            double val = value is double d ? d : 0;
            double max = 60;
            double totalDashUnits = 35.5;

            if (parameter is string s)
            {
                string[] parts = s.Split(',');
                if (parts.Length >= 1 && double.TryParse(parts[0].Trim(), out double m))
                    max = m;
                if (parts.Length >= 2 && double.TryParse(parts[1].Trim(), out double dash))
                    totalDashUnits = dash;
            }

            double ratio = Math.Clamp(val / max, 0, 1);
            double filled = ratio * totalDashUnits;
            double gap = totalDashUnits - filled + 5;

            return new DoubleCollection { filled, gap };
        }
        public object ConvertBack(object v, Type t, object p, CultureInfo c) =>
            throw new NotSupportedException();
    }

    public class BoolToVisibilityConverter : IValueConverter
    {
        public object Convert(object value, Type t, object p, CultureInfo c) =>
            value is bool b && b ? Visibility.Visible : Visibility.Collapsed;
        public object ConvertBack(object v, Type t, object p, CultureInfo c) =>
            throw new NotSupportedException();
    }

    public class SafetyToBorderConverter : IValueConverter
    {
        public object Convert(object value, Type t, object p, CultureInfo c) =>
            value is bool b && b
                ? new SolidColorBrush((Color)ColorConverter.ConvertFromString("#FF4070"))
                : new SolidColorBrush((Color)ColorConverter.ConvertFromString("#35354D"));
        public object ConvertBack(object v, Type t, object p, CultureInfo c) =>
            throw new NotSupportedException();
    }
}