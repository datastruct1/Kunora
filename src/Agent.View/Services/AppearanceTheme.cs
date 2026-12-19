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
        Dark
    }

    public enum UiVisualStyle
    {
        Default,
        Material3,
        Win11Fluent,
        JetBrainsDev,
        ScadaConsole
    }

    /// <summary>
    /// 全局外观与视觉风格引擎：
    /// 支持 浅色/深色 × 5 套 UI 视觉风格（默认工业风 / Google Material 3 / Windows 11 Fluent / JetBrains 极客风 / SCADA 控制台）共 10 套组合，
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

        public static ThemeColorMode ColorMode { get; private set; } = ThemeColorMode.Light;
        public static UiVisualStyle VisualStyle { get; private set; } = UiVisualStyle.Default;

        public static event EventHandler ThemeChanged;

        public static void Initialize()
        {
            LoadPreferences();
            Apply(false);
        }

        public static void SetAppearance(ThemeColorMode colorMode, UiVisualStyle visualStyle)
        {
            if (ColorMode == colorMode && VisualStyle == visualStyle)
                return;

            ColorMode = colorMode;
            VisualStyle = visualStyle;
            SavePreferences();
            Apply(SystemParameters.ClientAreaAnimation);
            ThemeChanged?.Invoke(null, EventArgs.Empty);
        }

        public static string GetSummary()
        {
            var modeText = ColorMode == ThemeColorMode.Dark ? "深色模式" : "浅色模式";
            string styleText;
            switch (VisualStyle)
            {
                case UiVisualStyle.Material3:
                    styleText = "Google Material 3";
                    break;
                case UiVisualStyle.Win11Fluent:
                    styleText = "Windows 11 Fluent";
                    break;
                case UiVisualStyle.JetBrainsDev:
                    styleText = "JetBrains 极客风";
                    break;
                case UiVisualStyle.ScadaConsole:
                    styleText = "SCADA 控制台";
                    break;
                default:
                    styleText = "默认工业风";
                    break;
            }
            return $"{modeText} · {styleText}";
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
            var palette = BuildPalette(ColorMode, VisualStyle);

            foreach (var kv in palette)
            {
                SetAnimatedBrush(resources, kv.Key, kv.Value, animate);
            }

            ApplyShapeAndElevationTokens(resources, ColorMode, VisualStyle);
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
                case UiVisualStyle.Material3:
                    resources["RadiusXs"] = new CornerRadius(8);
                    resources["RadiusSm"] = new CornerRadius(14);
                    resources["RadiusMd"] = new CornerRadius(20);
                    resources["ButtonCornerRadius"] = new CornerRadius(18);
                    resources["ComposerCornerRadius"] = new CornerRadius(24);
                    resources["AssistantBubbleCornerRadius"] = new CornerRadius(18);
                    resources["SecondaryButtonBorderThickness"] = new Thickness(0);
                    resources["ComposerDockBorderThickness"] = new Thickness(0);
                    resources["AssistantBubbleBorderThickness"] = new Thickness(1);
                    resources["ControlHeight"] = 34.0;
                    resources["ControlHeightSm"] = 30.0;
                    resources["CardElevationEffect"] = CreateElevationShadow(
                        mode == ThemeColorMode.Dark ? "#000000" : "#1A3358",
                        mode == ThemeColorMode.Dark ? 0.38 : 0.11,
                        18,
                        4);
                    break;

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

                case UiVisualStyle.JetBrainsDev:
                    resources["RadiusXs"] = new CornerRadius(3);
                    resources["RadiusSm"] = new CornerRadius(6);
                    resources["RadiusMd"] = new CornerRadius(7);
                    resources["ButtonCornerRadius"] = new CornerRadius(5);
                    resources["ComposerCornerRadius"] = new CornerRadius(6);
                    resources["AssistantBubbleCornerRadius"] = new CornerRadius(6);
                    resources["SecondaryButtonBorderThickness"] = new Thickness(1);
                    resources["ComposerDockBorderThickness"] = new Thickness(0, 1, 0, 0);
                    resources["AssistantBubbleBorderThickness"] = new Thickness(1);
                    resources["ControlHeight"] = 30.0;
                    resources["ControlHeightSm"] = 26.0;
                    resources["CardElevationEffect"] = CreateElevationShadow("#000000", 0, 0, 0);
                    break;

                case UiVisualStyle.ScadaConsole:
                    resources["RadiusXs"] = new CornerRadius(1);
                    resources["RadiusSm"] = new CornerRadius(2);
                    resources["RadiusMd"] = new CornerRadius(2);
                    resources["ButtonCornerRadius"] = new CornerRadius(2);
                    resources["ComposerCornerRadius"] = new CornerRadius(2);
                    resources["AssistantBubbleCornerRadius"] = new CornerRadius(2);
                    resources["SecondaryButtonBorderThickness"] = new Thickness(1);
                    resources["ComposerDockBorderThickness"] = new Thickness(0, 1, 0, 0);
                    resources["AssistantBubbleBorderThickness"] = new Thickness(3, 0, 0, 0);
                    resources["ControlHeight"] = 31.0;
                    resources["ControlHeightSm"] = 27.0;
                    resources["CardElevationEffect"] = CreateElevationShadow("#000000", 0, 0, 0);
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
            switch (style)
            {
                case UiVisualStyle.Material3:
                    return mode == ThemeColorMode.Dark ? BuildMaterialDark() : BuildMaterialLight();
                case UiVisualStyle.Win11Fluent:
                    return mode == ThemeColorMode.Dark ? BuildWin11FluentDark() : BuildWin11FluentLight();
                case UiVisualStyle.JetBrainsDev:
                    return mode == ThemeColorMode.Dark ? BuildJetBrainsDark() : BuildJetBrainsLight();
                case UiVisualStyle.ScadaConsole:
                    return mode == ThemeColorMode.Dark ? BuildScadaDark() : BuildScadaLight();
                default:
                    return mode == ThemeColorMode.Dark ? BuildDefaultDark() : BuildDefaultLight();
            }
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

        // 3. Google Material 3 - 浅色（鲜明蓝调 Tonal 画布 + 纯白抬升卡片 + 无边框 Tonal 次按钮）
        private static Dictionary<string, string> BuildMaterialLight()
        {
            return new Dictionary<string, string>
            {
                ["AccentBrush"] = "#1A73E8",
                ["AccentHoverBrush"] = "#1557B0",
                ["AccentPressedBrush"] = "#124994",
                ["AccentSoftBrush"] = "#D3E3FD",
                ["AccentBorderBrush"] = "#A8C7FA",
                ["AccentTextBrush"] = "#0B57D0",

                ["AppBackgroundBrush"] = "#E9EFF8",
                ["TitleBarBackgroundBrush"] = "#E3EAF6",
                ["StatusBarBackgroundBrush"] = "#E3EAF6",
                ["ChatCanvasBrush"] = "#EDF2FA",
                ["ComposerDockBackgroundBrush"] = "#00FFFFFF",
                ["SurfacePrimaryBrush"] = "#FFFFFF",
                ["SurfaceSecondaryBrush"] = "#E5ECF7",
                ["SurfaceSubtleBrush"] = "#DBE4F3",
                ["SurfaceHoverBrush"] = "#D2DDEF",
                ["SurfacePressedBrush"] = "#C4D3EB",

                ["SecondaryButtonBackgroundBrush"] = "#D3E3FD",
                ["SecondaryButtonHoverBrush"] = "#C2D7FA",
                ["SecondaryButtonPressedBrush"] = "#A8C7FA",
                ["SecondaryButtonForegroundBrush"] = "#041E49",
                ["SecondaryButtonBorderBrush"] = "#00FFFFFF",

                ["WindowActiveBorderBrush"] = "#AEC2DE",
                ["WindowInactiveBorderBrush"] = "#CCD6E6",
                ["BorderSubtleBrush"] = "#D8E1EE",
                ["BorderDefaultBrush"] = "#BECBDD",
                ["BorderHoverBrush"] = "#7EA2D6",

                ["TextPrimaryBrush"] = "#1F1F1F",
                ["TextSecondaryBrush"] = "#444746",
                ["TextMutedBrush"] = "#6E7379",
                ["TextOnAccentBrush"] = "#FFFFFF",

                ["StatusSuccessBrush"] = "#146C2E",
                ["StatusWarningBrush"] = "#B06000",
                ["StatusDangerBrush"] = "#B3261E",
                ["StatusDangerHoverBrush"] = "#9C1E17",
                ["StatusDangerSoftBrush"] = "#FCE8E6",

                ["ScrollThumbBrush"] = "#BCC7D8",
                ["ScrollThumbHoverBrush"] = "#92A3BD",
                ["ScrollThumbPressedBrush"] = "#7186A6",

                ["UserMessageBackgroundBrush"] = "#C2E7FF",
                ["UserMessageBorderBrush"] = "#A8D5F5",
                ["AssistantMessageBackgroundBrush"] = "#FFFFFF",
                ["AssistantBubbleBorderBrush"] = "#DCE4F2",

                ["CodeBlockBackgroundBrush"] = "#F2F6FC",
                ["CodeBlockHeaderBrush"] = "#E2EBF8",
                ["CodeBlockBorderBrush"] = "#C9D8EE",
                ["InlineCodeBackgroundBrush"] = "#E4ECF8",
                ["InlineCodeForegroundBrush"] = "#0B57D0",

                ["SyntaxKeywordBrush"] = "#1558D6",
                ["SyntaxTypeBrush"] = "#007B83",
                ["SyntaxStringBrush"] = "#137333",
                ["SyntaxCommentBrush"] = "#6E7781",
                ["SyntaxNumberBrush"] = "#B06000",

                ["TableHeaderBackgroundBrush"] = "#E3EBF7",
                ["TableStripeBackgroundBrush"] = "#F6F9FD"
            };
        }

        // 4. Google Material 3 - 深色（深幽蓝黑画布 + 抬升卡片 + 无边框 Tonal 次按钮）
        private static Dictionary<string, string> BuildMaterialDark()
        {
            return new Dictionary<string, string>
            {
                ["AccentBrush"] = "#5C9EFF",
                ["AccentHoverBrush"] = "#78AFFF",
                ["AccentPressedBrush"] = "#4088F5",
                ["AccentSoftBrush"] = "#26406B",
                ["AccentBorderBrush"] = "#3E67A8",
                ["AccentTextBrush"] = "#A8C7FA",

                ["AppBackgroundBrush"] = "#0C1017",
                ["TitleBarBackgroundBrush"] = "#10151E",
                ["StatusBarBackgroundBrush"] = "#10151E",
                ["ChatCanvasBrush"] = "#0F131A",
                ["ComposerDockBackgroundBrush"] = "#00FFFFFF",
                ["SurfacePrimaryBrush"] = "#1B212C",
                ["SurfaceSecondaryBrush"] = "#232A38",
                ["SurfaceSubtleBrush"] = "#2B3445",
                ["SurfaceHoverBrush"] = "#343F54",
                ["SurfacePressedBrush"] = "#3E4B63",

                ["SecondaryButtonBackgroundBrush"] = "#2A4369",
                ["SecondaryButtonHoverBrush"] = "#355380",
                ["SecondaryButtonPressedBrush"] = "#3F6296",
                ["SecondaryButtonForegroundBrush"] = "#D3E3FD",
                ["SecondaryButtonBorderBrush"] = "#00FFFFFF",

                ["WindowActiveBorderBrush"] = "#3B4861",
                ["WindowInactiveBorderBrush"] = "#262F3F",
                ["BorderSubtleBrush"] = "#2A3343",
                ["BorderDefaultBrush"] = "#3A465B",
                ["BorderHoverBrush"] = "#6282B8",

                ["TextPrimaryBrush"] = "#E4E8F1",
                ["TextSecondaryBrush"] = "#C0C7D4",
                ["TextMutedBrush"] = "#8A93A5",
                ["TextOnAccentBrush"] = "#FFFFFF",

                ["StatusSuccessBrush"] = "#6DD58C",
                ["StatusWarningBrush"] = "#F2B84B",
                ["StatusDangerBrush"] = "#F2B8B5",
                ["StatusDangerHoverBrush"] = "#F9DEDC",
                ["StatusDangerSoftBrush"] = "#412122",

                ["ScrollThumbBrush"] = "#3D475C",
                ["ScrollThumbHoverBrush"] = "#566480",
                ["ScrollThumbPressedBrush"] = "#7081A3",

                ["UserMessageBackgroundBrush"] = "#004A77",
                ["UserMessageBorderBrush"] = "#196BA0",
                ["AssistantMessageBackgroundBrush"] = "#1B212C",
                ["AssistantBubbleBorderBrush"] = "#2C3648",

                ["CodeBlockBackgroundBrush"] = "#12161E",
                ["CodeBlockHeaderBrush"] = "#1A202B",
                ["CodeBlockBorderBrush"] = "#2D3648",
                ["InlineCodeBackgroundBrush"] = "#263042",
                ["InlineCodeForegroundBrush"] = "#A8C7FA",

                ["SyntaxKeywordBrush"] = "#8AB4F8",
                ["SyntaxTypeBrush"] = "#78D9EC",
                ["SyntaxStringBrush"] = "#81C995",
                ["SyntaxCommentBrush"] = "#8A93A2",
                ["SyntaxNumberBrush"] = "#FDD663",

                ["TableHeaderBackgroundBrush"] = "#232B3A",
                ["TableStripeBackgroundBrush"] = "#191F29"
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

        // 7. JetBrains 极客开发风 - 浅色（IntelliJ / GitHub Light）
        private static Dictionary<string, string> BuildJetBrainsLight()
        {
            return new Dictionary<string, string>
            {
                ["AccentBrush"] = "#3574F0",
                ["AccentHoverBrush"] = "#2B65D9",
                ["AccentPressedBrush"] = "#2356BD",
                ["AccentSoftBrush"] = "#EDF3FF",
                ["AccentBorderBrush"] = "#A8C4FA",
                ["AccentTextBrush"] = "#2459C7",

                ["AppBackgroundBrush"] = "#F2F4F7",
                ["TitleBarBackgroundBrush"] = "#ECEFF3",
                ["StatusBarBackgroundBrush"] = "#ECEFF3",
                ["ChatCanvasBrush"] = "#FFFFFF",
                ["ComposerDockBackgroundBrush"] = "#F7F8FA",
                ["SurfacePrimaryBrush"] = "#FFFFFF",
                ["SurfaceSecondaryBrush"] = "#F7F8FA",
                ["SurfaceSubtleBrush"] = "#EBECF0",
                ["SurfaceHoverBrush"] = "#E6E8EE",
                ["SurfacePressedBrush"] = "#DFE1E5",

                ["SecondaryButtonBackgroundBrush"] = "#FFFFFF",
                ["SecondaryButtonHoverBrush"] = "#F7F8FA",
                ["SecondaryButtonPressedBrush"] = "#EBECF0",
                ["SecondaryButtonForegroundBrush"] = "#27282E",
                ["SecondaryButtonBorderBrush"] = "#D3D5DB",

                ["WindowActiveBorderBrush"] = "#AEB2BD",
                ["WindowInactiveBorderBrush"] = "#D3D5DB",
                ["BorderSubtleBrush"] = "#EBECF0",
                ["BorderDefaultBrush"] = "#D3D5DB",
                ["BorderHoverBrush"] = "#A8ADBD",

                ["TextPrimaryBrush"] = "#1F2329",
                ["TextSecondaryBrush"] = "#4F545F",
                ["TextMutedBrush"] = "#7E838F",
                ["TextOnAccentBrush"] = "#FFFFFF",

                ["StatusSuccessBrush"] = "#1F883D",
                ["StatusWarningBrush"] = "#9A6700",
                ["StatusDangerBrush"] = "#CF222E",
                ["StatusDangerHoverBrush"] = "#B51B26",
                ["StatusDangerSoftBrush"] = "#FFEBE9",

                ["ScrollThumbBrush"] = "#C9CDD6",
                ["ScrollThumbHoverBrush"] = "#A4AAB6",
                ["ScrollThumbPressedBrush"] = "#848B98",

                ["UserMessageBackgroundBrush"] = "#EDF3FF",
                ["UserMessageBorderBrush"] = "#BBD2FC",
                ["AssistantMessageBackgroundBrush"] = "#F9FAFC",
                ["AssistantBubbleBorderBrush"] = "#DFE1E5",

                ["CodeBlockBackgroundBrush"] = "#F7F8FA",
                ["CodeBlockHeaderBrush"] = "#EBECF0",
                ["CodeBlockBorderBrush"] = "#D3D5DB",
                ["InlineCodeBackgroundBrush"] = "#EBECF0",
                ["InlineCodeForegroundBrush"] = "#2459C7",

                ["SyntaxKeywordBrush"] = "#0033B3",
                ["SyntaxTypeBrush"] = "#00627A",
                ["SyntaxStringBrush"] = "#067D17",
                ["SyntaxCommentBrush"] = "#8C8C8C",
                ["SyntaxNumberBrush"] = "#1750EB",

                ["TableHeaderBackgroundBrush"] = "#F2F4F7",
                ["TableStripeBackgroundBrush"] = "#F9FAFC"
            };
        }

        // 8. JetBrains 极客开发风 - 深色（JetBrains New UI / Darcula）
        private static Dictionary<string, string> BuildJetBrainsDark()
        {
            return new Dictionary<string, string>
            {
                ["AccentBrush"] = "#3574F0",
                ["AccentHoverBrush"] = "#4682FA",
                ["AccentPressedBrush"] = "#2C63D1",
                ["AccentSoftBrush"] = "#2E436E",
                ["AccentBorderBrush"] = "#4A6CB0",
                ["AccentTextBrush"] = "#7AA8FF",

                ["AppBackgroundBrush"] = "#1E1F22",
                ["TitleBarBackgroundBrush"] = "#2B2D30",
                ["StatusBarBackgroundBrush"] = "#2B2D30",
                ["ChatCanvasBrush"] = "#1E1F22",
                ["ComposerDockBackgroundBrush"] = "#2B2D30",
                ["SurfacePrimaryBrush"] = "#2B2D30",
                ["SurfaceSecondaryBrush"] = "#26282E",
                ["SurfaceSubtleBrush"] = "#313338",
                ["SurfaceHoverBrush"] = "#393B40",
                ["SurfacePressedBrush"] = "#43454A",

                ["SecondaryButtonBackgroundBrush"] = "#2B2D30",
                ["SecondaryButtonHoverBrush"] = "#393B40",
                ["SecondaryButtonPressedBrush"] = "#43454A",
                ["SecondaryButtonForegroundBrush"] = "#BCBEC4",
                ["SecondaryButtonBorderBrush"] = "#4E5157",

                ["WindowActiveBorderBrush"] = "#4B4E54",
                ["WindowInactiveBorderBrush"] = "#35373C",
                ["BorderSubtleBrush"] = "#35373C",
                ["BorderDefaultBrush"] = "#43454A",
                ["BorderHoverBrush"] = "#5A5D64",

                ["TextPrimaryBrush"] = "#BCBEC4",
                ["TextSecondaryBrush"] = "#9DA0A8",
                ["TextMutedBrush"] = "#6F737A",
                ["TextOnAccentBrush"] = "#FFFFFF",

                ["StatusSuccessBrush"] = "#549159",
                ["StatusWarningBrush"] = "#D9A343",
                ["StatusDangerBrush"] = "#DB5C5C",
                ["StatusDangerHoverBrush"] = "#E57373",
                ["StatusDangerSoftBrush"] = "#402929",

                ["ScrollThumbBrush"] = "#46484E",
                ["ScrollThumbHoverBrush"] = "#5E6169",
                ["ScrollThumbPressedBrush"] = "#757982",

                ["UserMessageBackgroundBrush"] = "#253657",
                ["UserMessageBorderBrush"] = "#3B568A",
                ["AssistantMessageBackgroundBrush"] = "#26282E",
                ["AssistantBubbleBorderBrush"] = "#393B40",

                ["CodeBlockBackgroundBrush"] = "#191A1D",
                ["CodeBlockHeaderBrush"] = "#26282E",
                ["CodeBlockBorderBrush"] = "#393B40",
                ["InlineCodeBackgroundBrush"] = "#313338",
                ["InlineCodeForegroundBrush"] = "#7AA8FF",

                ["SyntaxKeywordBrush"] = "#CF8E6D",
                ["SyntaxTypeBrush"] = "#56A8F5",
                ["SyntaxStringBrush"] = "#6AAB73",
                ["SyntaxCommentBrush"] = "#7A7E85",
                ["SyntaxNumberBrush"] = "#2AACB8",

                ["TableHeaderBackgroundBrush"] = "#2B2D30",
                ["TableStripeBackgroundBrush"] = "#23252A"
            };
        }

        // 9. SCADA 控制台风 - 浅色（TIA Portal / HMI 硬朗金属面板 + 琥珀指示线）
        private static Dictionary<string, string> BuildScadaLight()
        {
            return new Dictionary<string, string>
            {
                ["AccentBrush"] = "#006B70",
                ["AccentHoverBrush"] = "#00575B",
                ["AccentPressedBrush"] = "#004448",
                ["AccentSoftBrush"] = "#DDF0F0",
                ["AccentBorderBrush"] = "#7EB8BA",
                ["AccentTextBrush"] = "#005458",

                ["AppBackgroundBrush"] = "#D9E0E7",
                ["TitleBarBackgroundBrush"] = "#CFD8E1",
                ["StatusBarBackgroundBrush"] = "#CFD8E1",
                ["ChatCanvasBrush"] = "#EBF0F4",
                ["ComposerDockBackgroundBrush"] = "#E1E7ED",
                ["SurfacePrimaryBrush"] = "#F7F9FB",
                ["SurfaceSecondaryBrush"] = "#E4EAF0",
                ["SurfaceSubtleBrush"] = "#DCE3EA",
                ["SurfaceHoverBrush"] = "#D2DBE4",
                ["SurfacePressedBrush"] = "#C4CFD9",

                ["SecondaryButtonBackgroundBrush"] = "#F2F5F8",
                ["SecondaryButtonHoverBrush"] = "#E4EAF0",
                ["SecondaryButtonPressedBrush"] = "#D2DBE4",
                ["SecondaryButtonForegroundBrush"] = "#17212B",
                ["SecondaryButtonBorderBrush"] = "#9AA8B6",

                ["WindowActiveBorderBrush"] = "#6F8091",
                ["WindowInactiveBorderBrush"] = "#AAB7C4",
                ["BorderSubtleBrush"] = "#C2CCD6",
                ["BorderDefaultBrush"] = "#A7B4C2",
                ["BorderHoverBrush"] = "#7B8C9E",

                ["TextPrimaryBrush"] = "#17212B",
                ["TextSecondaryBrush"] = "#3F4E5E",
                ["TextMutedBrush"] = "#667586",
                ["TextOnAccentBrush"] = "#FFFFFF",

                ["StatusSuccessBrush"] = "#167A4D",
                ["StatusWarningBrush"] = "#C97A00",
                ["StatusDangerBrush"] = "#B8251E",
                ["StatusDangerHoverBrush"] = "#9E1E18",
                ["StatusDangerSoftBrush"] = "#FBE9E8",

                ["ScrollThumbBrush"] = "#9AA8B7",
                ["ScrollThumbHoverBrush"] = "#79899A",
                ["ScrollThumbPressedBrush"] = "#5E6E80",

                ["UserMessageBackgroundBrush"] = "#DCEEEE",
                ["UserMessageBorderBrush"] = "#8FC2C4",
                ["AssistantMessageBackgroundBrush"] = "#F7F9FB",
                ["AssistantBubbleBorderBrush"] = "#C97A00",

                ["CodeBlockBackgroundBrush"] = "#EEF2F6",
                ["CodeBlockHeaderBrush"] = "#DCE3EA",
                ["CodeBlockBorderBrush"] = "#B5C1CD",
                ["InlineCodeBackgroundBrush"] = "#E2E8EE",
                ["InlineCodeForegroundBrush"] = "#005458",

                ["SyntaxKeywordBrush"] = "#004C99",
                ["SyntaxTypeBrush"] = "#006B70",
                ["SyntaxStringBrush"] = "#9A221A",
                ["SyntaxCommentBrush"] = "#536875",
                ["SyntaxNumberBrush"] = "#B56A00",

                ["TableHeaderBackgroundBrush"] = "#DCE3EA",
                ["TableStripeBackgroundBrush"] = "#F0F4F8"
            };
        }

        // 10. SCADA 控制台风 - 深色（中控室深钢蓝 + 高对比青绿 + 琥珀遥测条）
        private static Dictionary<string, string> BuildScadaDark()
        {
            return new Dictionary<string, string>
            {
                ["AccentBrush"] = "#009FA3",
                ["AccentHoverBrush"] = "#00B5BA",
                ["AccentPressedBrush"] = "#008387",
                ["AccentSoftBrush"] = "#143238",
                ["AccentBorderBrush"] = "#226870",
                ["AccentTextBrush"] = "#3DDAD7",

                ["AppBackgroundBrush"] = "#0E1217",
                ["TitleBarBackgroundBrush"] = "#12171E",
                ["StatusBarBackgroundBrush"] = "#12171E",
                ["ChatCanvasBrush"] = "#141A22",
                ["ComposerDockBackgroundBrush"] = "#182029",
                ["SurfacePrimaryBrush"] = "#1B232D",
                ["SurfaceSecondaryBrush"] = "#212B37",
                ["SurfaceSubtleBrush"] = "#283442",
                ["SurfaceHoverBrush"] = "#303E4E",
                ["SurfacePressedBrush"] = "#394A5C",

                ["SecondaryButtonBackgroundBrush"] = "#212B37",
                ["SecondaryButtonHoverBrush"] = "#2D3A4A",
                ["SecondaryButtonPressedBrush"] = "#394A5C",
                ["SecondaryButtonForegroundBrush"] = "#E2E9F0",
                ["SecondaryButtonBorderBrush"] = "#425266",

                ["WindowActiveBorderBrush"] = "#48596D",
                ["WindowInactiveBorderBrush"] = "#2B3644",
                ["BorderSubtleBrush"] = "#2B3644",
                ["BorderDefaultBrush"] = "#3B495B",
                ["BorderHoverBrush"] = "#586C84",

                ["TextPrimaryBrush"] = "#E2E9F0",
                ["TextSecondaryBrush"] = "#A7B5C6",
                ["TextMutedBrush"] = "#738396",
                ["TextOnAccentBrush"] = "#FFFFFF",

                ["StatusSuccessBrush"] = "#2BC48A",
                ["StatusWarningBrush"] = "#F0A500",
                ["StatusDangerBrush"] = "#EB5757",
                ["StatusDangerHoverBrush"] = "#F27474",
                ["StatusDangerSoftBrush"] = "#3B1E22",

                ["ScrollThumbBrush"] = "#3E4D60",
                ["ScrollThumbHoverBrush"] = "#556880",
                ["ScrollThumbPressedBrush"] = "#6E84A0",

                ["UserMessageBackgroundBrush"] = "#143238",
                ["UserMessageBorderBrush"] = "#246670",
                ["AssistantMessageBackgroundBrush"] = "#1B232D",
                ["AssistantBubbleBorderBrush"] = "#F0A500",

                ["CodeBlockBackgroundBrush"] = "#0F141B",
                ["CodeBlockHeaderBrush"] = "#19212B",
                ["CodeBlockBorderBrush"] = "#323F50",
                ["InlineCodeBackgroundBrush"] = "#222D3A",
                ["InlineCodeForegroundBrush"] = "#3DDAD7",

                ["SyntaxKeywordBrush"] = "#4FC3F7",
                ["SyntaxTypeBrush"] = "#4DD0E1",
                ["SyntaxStringBrush"] = "#A5D6A7",
                ["SyntaxCommentBrush"] = "#78909C",
                ["SyntaxNumberBrush"] = "#FFB74D",

                ["TableHeaderBackgroundBrush"] = "#202A36",
                ["TableStripeBackgroundBrush"] = "#182029"
            };
        }
    }
}
