using Microsoft.Win32;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace Agent.View.Services
{
    public enum ThemeColorMode
    {
        Light,
        Dark,
        System
    }

    public enum UiVisualStyle
    {
        Default,
        Win11Fluent
    }

    /// <summary>
    /// 全局外观与视觉风格引擎：
    /// 支持 浅色/深色/跟随系统 × 2 套 UI 视觉风格（默认工业风 / Windows 11 Fluent），
    /// 运行时动态切换画刷、圆角、边框厚度与投影并自动持久化。
    /// </summary>
    public static class AppearanceTheme
    {
        private sealed class AppearanceConfig
        {
            public string ColorMode { get; set; } = "Light";
            public string VisualStyle { get; set; } = "Default";
        }

        private static readonly string ConfigDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PortalAgent");

        private static readonly string PreferencePath = Path.Combine(ConfigDir, "appearance.json");
        private static readonly string LegacyPreferencePath = Path.Combine(ConfigDir, "theme.txt");

        private static bool _systemEventsSubscribed;

        public static ThemeColorMode ColorMode { get; private set; } = ThemeColorMode.Light;
        public static ThemeColorMode EffectiveColorMode { get; private set; } = ThemeColorMode.Light;
        public static bool IsDarkEffective => EffectiveColorMode == ThemeColorMode.Dark;
        public static UiVisualStyle VisualStyle { get; private set; } = UiVisualStyle.Default;

        public static event EventHandler ThemeChanged;

        public static void Initialize()
        {
            LoadPreferences();
            EffectiveColorMode = ResolveEffectiveColorMode(ColorMode);
            Apply(false);

            if (!_systemEventsSubscribed)
            {
                SystemEvents.UserPreferenceChanged += OnSystemUserPreferenceChanged;
                _systemEventsSubscribed = true;
            }
        }

        public static void Shutdown()
        {
            if (_systemEventsSubscribed)
            {
                SystemEvents.UserPreferenceChanged -= OnSystemUserPreferenceChanged;
                _systemEventsSubscribed = false;
            }
        }

        public static void SetAppearance(ThemeColorMode colorMode, UiVisualStyle visualStyle)
        {
            var resolved = ResolveEffectiveColorMode(colorMode);
            if (ColorMode == colorMode && VisualStyle == visualStyle && EffectiveColorMode == resolved)
                return;

            ColorMode = colorMode;
            VisualStyle = visualStyle;
            EffectiveColorMode = resolved;
            SavePreferences();
            Apply(SystemParameters.ClientAreaAnimation);
            ThemeChanged?.Invoke(null, EventArgs.Empty);
        }

        public static string GetSummary()
        {
            string modeText;
            switch (ColorMode)
            {
                case ThemeColorMode.Dark:
                    modeText = "深色模式";
                    break;
                case ThemeColorMode.System:
                    modeText = IsDarkEffective ? "跟随系统（深色）" : "跟随系统（浅色）";
                    break;
                default:
                    modeText = "浅色模式";
                    break;
            }

            var styleText = VisualStyle == UiVisualStyle.Win11Fluent
                ? "Windows 11 Fluent"
                : "默认工业风";
            return $"{modeText} · {styleText}";
        }

        private static ThemeColorMode ResolveEffectiveColorMode(ThemeColorMode mode)
        {
            return mode == ThemeColorMode.System ? DetectSystemColorMode() : mode;
        }

        private static ThemeColorMode DetectSystemColorMode()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    var value = key?.GetValue("AppsUseLightTheme");
                    if (value is int intValue && intValue == 0)
                        return ThemeColorMode.Dark;
                }
            }
            catch
            {
                // 无法读取系统主题注册表时回退为浅色
            }
            return ThemeColorMode.Light;
        }

        private static void OnSystemUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (ColorMode != ThemeColorMode.System)
                return;

            var resolved = DetectSystemColorMode();
            if (resolved == EffectiveColorMode)
                return;

            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher == null)
                return;

            dispatcher.BeginInvoke(new Action(() =>
            {
                if (ColorMode != ThemeColorMode.System)
                    return;

                EffectiveColorMode = resolved;
                Apply(SystemParameters.ClientAreaAnimation);
                ThemeChanged?.Invoke(null, EventArgs.Empty);
            }));
        }

        private static void LoadPreferences()
        {
            try
            {
                if (File.Exists(PreferencePath))
                {
                    var json = File.ReadAllText(PreferencePath);
                    var cfg = JsonConvert.DeserializeObject<AppearanceConfig>(json);
                    if (cfg != null)
                    {
                        if (Enum.TryParse(cfg.ColorMode, true, out ThemeColorMode parsedMode))
                            ColorMode = parsedMode;
                        if (Enum.TryParse(cfg.VisualStyle, true, out UiVisualStyle parsedStyle))
                            VisualStyle = parsedStyle;
                        else
                            VisualStyle = UiVisualStyle.Default;
                        return;
                    }
                }

                // 兼容旧版 theme.txt
                if (File.Exists(LegacyPreferencePath))
                {
                    var raw = File.ReadAllText(LegacyPreferencePath).Trim();
                    ColorMode = string.Equals(raw, "dark", StringComparison.OrdinalIgnoreCase)
                        ? ThemeColorMode.Dark
                        : ThemeColorMode.Light;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (JsonException) { }
        }

        private static void SavePreferences()
        {
            try
            {
                Directory.CreateDirectory(ConfigDir);
                var cfg = new AppearanceConfig
                {
                    ColorMode = ColorMode.ToString(),
                    VisualStyle = VisualStyle.ToString()
                };
                File.WriteAllText(PreferencePath, JsonConvert.SerializeObject(cfg, Formatting.Indented));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private static void Apply(bool animate)
        {
            if (Application.Current == null)
                return;

            var resources = Application.Current.Resources;
            var palette = BuildPalette(EffectiveColorMode, VisualStyle);

            foreach (var kv in palette)
            {
                SetAnimatedBrush(resources, kv.Key, kv.Value, animate);
            }

            ApplyShapeAndElevationTokens(resources, EffectiveColorMode, VisualStyle);
        }

        private static void SetAnimatedBrush(ResourceDictionary resources, string key, string hex, bool animate)
        {
            var target = (Color)ColorConverter.ConvertFromString(hex);
            var previous = resources[key] as SolidColorBrush;
            var brush = new SolidColorBrush(target);

            if (animate && previous != null && !previous.Color.Equals(target))
            {
                var animation = new ColorAnimation(previous.Color, target, TimeSpan.FromMilliseconds(180))
                {
                    EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
                    FillBehavior = FillBehavior.Stop
                };
                brush.BeginAnimation(SolidColorBrush.ColorProperty, animation);
            }

            resources[key] = brush;
        }

        private static void ApplyShapeAndElevationTokens(ResourceDictionary resources, ThemeColorMode mode, UiVisualStyle style)
        {
            switch (style)
            {
                case UiVisualStyle.Win11Fluent:
                    resources["RadiusXs"] = new CornerRadius(4);
                    resources["RadiusSm"] = new CornerRadius(8);
                    resources["RadiusMd"] = new CornerRadius(10);
                    resources["ButtonCornerRadius"] = new CornerRadius(6);
                    resources["ComposerCornerRadius"] = new CornerRadius(8);
                    resources["AssistantBubbleCornerRadius"] = new CornerRadius(8);
                    resources["SecondaryButtonBorderThickness"] = new Thickness(1);
                    resources["ComposerDockBorderThickness"] = new Thickness(0, 1, 0, 0);
                    resources["AssistantBubbleBorderThickness"] = new Thickness(1);
                    resources["ControlHeight"] = 32.0;
                    resources["ControlHeightSm"] = 28.0;
                    resources["CardElevationEffect"] = CreateElevationShadow(
                        "#000000",
                        mode == ThemeColorMode.Dark ? 0.24 : 0.06,
                        mode == ThemeColorMode.Dark ? 12 : 10,
                        2);
                    break;

                default:
                    resources["RadiusXs"] = new CornerRadius(2);
                    resources["RadiusSm"] = new CornerRadius(4);
                    resources["RadiusMd"] = new CornerRadius(6);
                    resources["ButtonCornerRadius"] = new CornerRadius(4);
                    resources["ComposerCornerRadius"] = new CornerRadius(4);
                    resources["AssistantBubbleCornerRadius"] = new CornerRadius(4);
                    resources["SecondaryButtonBorderThickness"] = new Thickness(1);
                    resources["ComposerDockBorderThickness"] = new Thickness(0, 1, 0, 0);
                    resources["AssistantBubbleBorderThickness"] = new Thickness(2.5, 0, 0, 0);
                    resources["ControlHeight"] = 32.0;
                    resources["ControlHeightSm"] = 28.0;
                    resources["CardElevationEffect"] = CreateElevationShadow("#000000", 0, 0, 0);
                    break;
            }
        }

        private static DropShadowEffect CreateElevationShadow(string colorHex, double opacity, double blurRadius, double shadowDepth)
        {
            var shadow = new DropShadowEffect
            {
                Color = (Color)ColorConverter.ConvertFromString(colorHex),
                Opacity = opacity,
                BlurRadius = blurRadius,
                ShadowDepth = shadowDepth,
                Direction = 270
            };
            shadow.Freeze();
            return shadow;
        }

        private static Dictionary<string, string> BuildPalette(ThemeColorMode mode, UiVisualStyle style)
        {
            if (style == UiVisualStyle.Win11Fluent)
                return mode == ThemeColorMode.Dark ? BuildWin11FluentDark() : BuildWin11FluentLight();

            return mode == ThemeColorMode.Dark ? BuildDefaultDark() : BuildDefaultLight();
        }

        // 1. 默认工业风 - 浅色（Siemens Petrol + Cool Slate）
        private static Dictionary<string, string> BuildDefaultLight()
        {
            return new Dictionary<string, string>
            {
                ["AccentBrush"] = "#008787",
                ["AccentHoverBrush"] = "#007070",
                ["AccentPressedBrush"] = "#005A5A",
                ["AccentSoftBrush"] = "#E6F4F4",
                ["AccentBorderBrush"] = "#8FCBCB",
                ["AccentTextBrush"] = "#006666",

                ["AppBackgroundBrush"] = "#ECEFF3",
                ["TitleBarBackgroundBrush"] = "#E8ECEF",
                ["StatusBarBackgroundBrush"] = "#E8ECEF",
                ["ChatCanvasBrush"] = "#FFFFFF",
                ["ComposerDockBackgroundBrush"] = "#F5F7F9",
                ["SurfacePrimaryBrush"] = "#FFFFFF",
                ["SurfaceSecondaryBrush"] = "#F5F7F9",
                ["SurfaceSubtleBrush"] = "#F0F4F7",
                ["SurfaceHoverBrush"] = "#E5EAEF",
                ["SurfacePressedBrush"] = "#D9E1E8",

                ["SecondaryButtonBackgroundBrush"] = "#FFFFFF",
                ["SecondaryButtonHoverBrush"] = "#F5F7F9",
                ["SecondaryButtonPressedBrush"] = "#D9E1E8",
                ["SecondaryButtonForegroundBrush"] = "#1B222A",
                ["SecondaryButtonBorderBrush"] = "#C3CCD6",

                ["WindowActiveBorderBrush"] = "#8E9BA8",
                ["WindowInactiveBorderBrush"] = "#C5CDD6",
                ["BorderSubtleBrush"] = "#DCE1E7",
                ["BorderDefaultBrush"] = "#C3CCD6",
                ["BorderHoverBrush"] = "#95A3B3",

                ["TextPrimaryBrush"] = "#1B222A",
                ["TextSecondaryBrush"] = "#4B5766",
                ["TextMutedBrush"] = "#7B8796",
                ["TextOnAccentBrush"] = "#FFFFFF",

                ["StatusSuccessBrush"] = "#1D8A56",
                ["StatusWarningBrush"] = "#C67B17",
                ["StatusDangerBrush"] = "#C42B1C",
                ["StatusDangerHoverBrush"] = "#B32417",
                ["StatusDangerSoftBrush"] = "#FDECEB",

                ["ScrollThumbBrush"] = "#C2CBD5",
                ["ScrollThumbHoverBrush"] = "#9BA8B7",
                ["ScrollThumbPressedBrush"] = "#7C8B9C",

                ["UserMessageBackgroundBrush"] = "#E5F3F3",
                ["UserMessageBorderBrush"] = "#B8DDDD",
                ["AssistantMessageBackgroundBrush"] = "#FFFFFF",
                ["AssistantBubbleBorderBrush"] = "#008787",

                ["CodeBlockBackgroundBrush"] = "#F5F7FA",
                ["CodeBlockHeaderBrush"] = "#E9EEF3",
                ["CodeBlockBorderBrush"] = "#D3DCE5",
                ["InlineCodeBackgroundBrush"] = "#ECF1F5",
                ["InlineCodeForegroundBrush"] = "#005F5F",

                ["SyntaxKeywordBrush"] = "#005CC5",
                ["SyntaxTypeBrush"] = "#007777",
                ["SyntaxStringBrush"] = "#A31515",
                ["SyntaxCommentBrush"] = "#5E7A62",
                ["SyntaxNumberBrush"] = "#B45309",

                ["TableHeaderBackgroundBrush"] = "#EDF2F6",
                ["TableStripeBackgroundBrush"] = "#F8FAFC"
            };
        }

        // 2. 默认工业风 - 深色（Deep Cool Slate + Bright Petrol）
        private static Dictionary<string, string> BuildDefaultDark()
        {
            return new Dictionary<string, string>
            {
                ["AccentBrush"] = "#20B2AA",
                ["AccentHoverBrush"] = "#2CC5BC",
                ["AccentPressedBrush"] = "#18948D",
                ["AccentSoftBrush"] = "#1B3538",
                ["AccentBorderBrush"] = "#2D6A6B",
                ["AccentTextBrush"] = "#56DDD5",

                ["AppBackgroundBrush"] = "#14181F",
                ["TitleBarBackgroundBrush"] = "#11151B",
                ["StatusBarBackgroundBrush"] = "#11151B",
                ["ChatCanvasBrush"] = "#1B212B",
                ["ComposerDockBackgroundBrush"] = "#212834",
                ["SurfacePrimaryBrush"] = "#1B212B",
                ["SurfaceSecondaryBrush"] = "#212834",
                ["SurfaceSubtleBrush"] = "#27303E",
                ["SurfaceHoverBrush"] = "#2C3747",
                ["SurfacePressedBrush"] = "#344154",

                ["SecondaryButtonBackgroundBrush"] = "#212834",
                ["SecondaryButtonHoverBrush"] = "#2C3747",
                ["SecondaryButtonPressedBrush"] = "#344154",
                ["SecondaryButtonForegroundBrush"] = "#E6ECF4",
                ["SecondaryButtonBorderBrush"] = "#3B4759",

                ["WindowActiveBorderBrush"] = "#3D4B61",
                ["WindowInactiveBorderBrush"] = "#2A3342",
                ["BorderSubtleBrush"] = "#2B3443",
                ["BorderDefaultBrush"] = "#3B4759",
                ["BorderHoverBrush"] = "#54647B",

                ["TextPrimaryBrush"] = "#E6ECF4",
                ["TextSecondaryBrush"] = "#ABB7C8",
                ["TextMutedBrush"] = "#7E8C9F",
                ["TextOnAccentBrush"] = "#FFFFFF",

                ["StatusSuccessBrush"] = "#36B37E",
                ["StatusWarningBrush"] = "#E5A035",
                ["StatusDangerBrush"] = "#E05D52",
                ["StatusDangerHoverBrush"] = "#EC7368",
                ["StatusDangerSoftBrush"] = "#3B2223",

                ["ScrollThumbBrush"] = "#3E4A5E",
                ["ScrollThumbHoverBrush"] = "#56657D",
                ["ScrollThumbPressedBrush"] = "#6E809C",

                ["UserMessageBackgroundBrush"] = "#1E3239",
                ["UserMessageBorderBrush"] = "#2D555E",
                ["AssistantMessageBackgroundBrush"] = "#1F2631",
                ["AssistantBubbleBorderBrush"] = "#20B2AA",

                ["CodeBlockBackgroundBrush"] = "#131820",
                ["CodeBlockHeaderBrush"] = "#1A212C",
                ["CodeBlockBorderBrush"] = "#2B3544",
                ["InlineCodeBackgroundBrush"] = "#273242",
                ["InlineCodeForegroundBrush"] = "#6BE2DA",

                ["SyntaxKeywordBrush"] = "#61AFEF",
                ["SyntaxTypeBrush"] = "#4EC9B0",
                ["SyntaxStringBrush"] = "#CE9178",
                ["SyntaxCommentBrush"] = "#7A937E",
                ["SyntaxNumberBrush"] = "#E5C07B",

                ["TableHeaderBackgroundBrush"] = "#252E3C",
                ["TableStripeBackgroundBrush"] = "#1F2631"
            };
        }

        // 5. Windows 11 Fluent 素雅风 - 浅色（中性 Mica 灰白 + 微软 Fluent 蓝）
        private static Dictionary<string, string> BuildWin11FluentLight()
        {
            return new Dictionary<string, string>
            {
                ["AccentBrush"] = "#0067C0",
                ["AccentHoverBrush"] = "#005A9E",
                ["AccentPressedBrush"] = "#004E8C",
                ["AccentSoftBrush"] = "#EBF3FC",
                ["AccentBorderBrush"] = "#99C2E8",
                ["AccentTextBrush"] = "#005A9E",

                ["AppBackgroundBrush"] = "#F3F3F3",
                ["TitleBarBackgroundBrush"] = "#EEEEEE",
                ["StatusBarBackgroundBrush"] = "#EEEEEE",
                ["ChatCanvasBrush"] = "#F9F9F9",
                ["ComposerDockBackgroundBrush"] = "#F3F3F3",
                ["SurfacePrimaryBrush"] = "#FFFFFF",
                ["SurfaceSecondaryBrush"] = "#F6F6F6",
                ["SurfaceSubtleBrush"] = "#EFEFEF",
                ["SurfaceHoverBrush"] = "#EAEAEA",
                ["SurfacePressedBrush"] = "#E0E0E0",

                ["SecondaryButtonBackgroundBrush"] = "#FFFFFF",
                ["SecondaryButtonHoverBrush"] = "#F5F5F5",
                ["SecondaryButtonPressedBrush"] = "#EAEAEA",
                ["SecondaryButtonForegroundBrush"] = "#1A1A1A",
                ["SecondaryButtonBorderBrush"] = "#D1D1D1",

                ["WindowActiveBorderBrush"] = "#BEBEBE",
                ["WindowInactiveBorderBrush"] = "#DADADA",
                ["BorderSubtleBrush"] = "#E5E5E5",
                ["BorderDefaultBrush"] = "#D1D1D1",
                ["BorderHoverBrush"] = "#B3B3B3",

                ["TextPrimaryBrush"] = "#1A1A1A",
                ["TextSecondaryBrush"] = "#5C5C5C",
                ["TextMutedBrush"] = "#808080",
                ["TextOnAccentBrush"] = "#FFFFFF",

                ["StatusSuccessBrush"] = "#0F7B0F",
                ["StatusWarningBrush"] = "#9D5D00",
                ["StatusDangerBrush"] = "#C42B1C",
                ["StatusDangerHoverBrush"] = "#A82417",
                ["StatusDangerSoftBrush"] = "#FDE7E9",

                ["ScrollThumbBrush"] = "#C2C2C2",
                ["ScrollThumbHoverBrush"] = "#A0A0A0",
                ["ScrollThumbPressedBrush"] = "#808080",

                ["UserMessageBackgroundBrush"] = "#EBF3FC",
                ["UserMessageBorderBrush"] = "#B7D4F0",
                ["AssistantMessageBackgroundBrush"] = "#FFFFFF",
                ["AssistantBubbleBorderBrush"] = "#E5E5E5",

                ["CodeBlockBackgroundBrush"] = "#F5F5F5",
                ["CodeBlockHeaderBrush"] = "#EBEBEB",
                ["CodeBlockBorderBrush"] = "#DCDCDC",
                ["InlineCodeBackgroundBrush"] = "#EFEFEF",
                ["InlineCodeForegroundBrush"] = "#005A9E",

                ["SyntaxKeywordBrush"] = "#005FB8",
                ["SyntaxTypeBrush"] = "#267F99",
                ["SyntaxStringBrush"] = "#A31515",
                ["SyntaxCommentBrush"] = "#008000",
                ["SyntaxNumberBrush"] = "#098658",

                ["TableHeaderBackgroundBrush"] = "#EFEFEF",
                ["TableStripeBackgroundBrush"] = "#F7F7F7"
            };
        }

        // 6. Windows 11 Fluent 素雅风 - 深色（深中性 Mica + 微软天蓝文字）
        private static Dictionary<string, string> BuildWin11FluentDark()
        {
            return new Dictionary<string, string>
            {
                ["AccentBrush"] = "#0F6CBD",
                ["AccentHoverBrush"] = "#115EA3",
                ["AccentPressedBrush"] = "#0C4F8A",
                ["AccentSoftBrush"] = "#1B334B",
                ["AccentBorderBrush"] = "#2B5B84",
                ["AccentTextBrush"] = "#60CDFF",

                ["AppBackgroundBrush"] = "#202020",
                ["TitleBarBackgroundBrush"] = "#1C1C1C",
                ["StatusBarBackgroundBrush"] = "#1C1C1C",
                ["ChatCanvasBrush"] = "#242424",
                ["ComposerDockBackgroundBrush"] = "#202020",
                ["SurfacePrimaryBrush"] = "#2B2B2B",
                ["SurfaceSecondaryBrush"] = "#323232",
                ["SurfaceSubtleBrush"] = "#383838",
                ["SurfaceHoverBrush"] = "#3D3D3D",
                ["SurfacePressedBrush"] = "#454545",

                ["SecondaryButtonBackgroundBrush"] = "#323232",
                ["SecondaryButtonHoverBrush"] = "#3D3D3D",
                ["SecondaryButtonPressedBrush"] = "#474747",
                ["SecondaryButtonForegroundBrush"] = "#F3F3F3",
                ["SecondaryButtonBorderBrush"] = "#4A4A4A",

                ["WindowActiveBorderBrush"] = "#484848",
                ["WindowInactiveBorderBrush"] = "#323232",
                ["BorderSubtleBrush"] = "#3A3A3A",
                ["BorderDefaultBrush"] = "#4A4A4A",
                ["BorderHoverBrush"] = "#666666",

                ["TextPrimaryBrush"] = "#F3F3F3",
                ["TextSecondaryBrush"] = "#C5C5C5",
                ["TextMutedBrush"] = "#8E8E8E",
                ["TextOnAccentBrush"] = "#FFFFFF",

                ["StatusSuccessBrush"] = "#6CCB5F",
                ["StatusWarningBrush"] = "#FCE100",
                ["StatusDangerBrush"] = "#FF99A4",
                ["StatusDangerHoverBrush"] = "#FFB3BC",
                ["StatusDangerSoftBrush"] = "#442726",

                ["ScrollThumbBrush"] = "#555555",
                ["ScrollThumbHoverBrush"] = "#707070",
                ["ScrollThumbPressedBrush"] = "#8A8A8A",

                ["UserMessageBackgroundBrush"] = "#1A344D",
                ["UserMessageBorderBrush"] = "#2B5B84",
                ["AssistantMessageBackgroundBrush"] = "#2B2B2B",
                ["AssistantBubbleBorderBrush"] = "#3E3E3E",

                ["CodeBlockBackgroundBrush"] = "#1B1B1B",
                ["CodeBlockHeaderBrush"] = "#252525",
                ["CodeBlockBorderBrush"] = "#3D3D3D",
                ["InlineCodeBackgroundBrush"] = "#353535",
                ["InlineCodeForegroundBrush"] = "#60CDFF",

                ["SyntaxKeywordBrush"] = "#569CD6",
                ["SyntaxTypeBrush"] = "#4EC9B0",
                ["SyntaxStringBrush"] = "#CE9178",
                ["SyntaxCommentBrush"] = "#6A9955",
                ["SyntaxNumberBrush"] = "#B5CEA8",

                ["TableHeaderBackgroundBrush"] = "#323232",
                ["TableStripeBackgroundBrush"] = "#272727"
            };
        }

    }
}
