using System;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Agent.View.Services
{
    // Application-wide appearance only; does not depend on chat or provider state.
    internal static class AppearanceTheme
    {
        private static readonly string PreferencePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PortalAgent", "theme.txt");

        private static readonly string[,] Palette =
        {
            { "WindowBrush", "#F5F7FB", "#141924" },
            { "PanelBrush", "#FFFFFF", "#1D2432" },
            { "TextBrush", "#182338", "#E6EBF5" },
            { "MutedBrush", "#62708A", "#9DAAC2" },
            { "LineBrush", "#DCE4F0", "#354156" },
            { "AccentBrush", "#4D60D5", "#A5B2FF" },
            { "FieldBrush", "#FFFFFF", "#222B3C" },
            { "FieldLineBrush", "#D6DEEB", "#425069" },
            { "ButtonSurfaceBrush", "#F0F3F9", "#283347" },
            { "ButtonTextBrush", "#42506B", "#D1DBF0" },
            { "HoverBrush", "#EDF1FF", "#2C3959" },
            { "SelectedBrush", "#E5EAFF", "#354571" },
            { "PressedBrush", "#D6E0FF", "#415585" },
            { "FocusBrush", "#7585E9", "#8D9DF5" },
            { "MessageBrush", "#EDF2FB", "#263651" },
            { "MessageLineBrush", "#DCE5F2", "#394D70" },
            { "SuccessBrush", "#23785C", "#7CD6B5" },
            { "DangerBrush", "#B34A5B", "#FFA2B3" },
            { "DangerHoverBrush", "#FFE7EB", "#512D3B" },
        };

        private static bool _isDark;

        public static void Initialize()
        {
            try { _isDark = File.Exists(PreferencePath) && File.ReadAllText(PreferencePath).Trim() == "dark"; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            Apply(false);
        }

        public static void Toggle()
        {
            _isDark = !_isDark;
            Apply(SystemParameters.ClientAreaAnimation);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(PreferencePath));
                File.WriteAllText(PreferencePath, _isDark ? "dark" : "light");
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static void Apply(bool animate)
        {
            var resources = Application.Current.Resources;
            resources["ThemeActionLabel"] = _isDark ? "浅色模式" : "深色模式";
            resources["ThemeActionIcon"] = Geometry.Parse(_isDark
                ? "M 11,8 A 3,3 0 1 1 5,8 A 3,3 0 1 1 11,8 Z M 8,0 V 2 M 8,14 V 16 M 0,8 H 2 M 14,8 H 16 M 2.3,2.3 L 3.7,3.7 M 12.3,12.3 L 13.7,13.7 M 2.3,13.7 L 3.7,12.3 M 12.3,3.7 L 13.7,2.3"
                : "M 8,1 A 7,7 0 1 0 15,10 A 6,6 0 0 1 8,1 Z");
            for (var i = 0; i < Palette.GetLength(0); i++)
            {
                var key = Palette[i, 0];
                var target = (Color)ColorConverter.ConvertFromString(Palette[i, _isDark ? 2 : 1]);
                var previous = resources[key] as SolidColorBrush;
                var brush = new SolidColorBrush(target);
                if (animate && previous != null && previous.Color != target)
                {
                    brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(previous.Color, target,
                        new Duration(TimeSpan.FromMilliseconds(200)))
                    {
                        EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
                        FillBehavior = FillBehavior.Stop
                    });
                }
                resources[key] = brush;
            }
        }
    }
}
