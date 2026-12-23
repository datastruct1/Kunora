using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Agent.View.Views
{
    public partial class SettingView : UserControl
    {
        public SettingView()
        {
            InitializeComponent();
            SizeChanged += OnSettingViewSizeChanged;
            SectionNavList.SelectionChanged += OnSectionSelectionChanged;
            Loaded += (s, e) => ApplyResponsiveLayout(ActualWidth);
        }

        private void OnSectionSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!IsLoaded)
                return;

            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            var fade = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease };
            var slide = new DoubleAnimation(8.0, 0.0, TimeSpan.FromMilliseconds(200)) { EasingFunction = ease };

            SectionContentArea.BeginAnimation(OpacityProperty, fade);
            SectionContentTranslate.BeginAnimation(TranslateTransform.YProperty, slide);
        }

        private void OnSettingViewSizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (e.WidthChanged)
            {
                ApplyResponsiveLayout(e.NewSize.Width);
            }
        }

        private void ApplyResponsiveLayout(double width)
        {
            if (width <= 0)
                return;

            // 1. 外层分组导航：宽屏左右分栏，窄屏 (<620) 自动折叠为顶部横向标签栏
            var isNarrowOuter = width < 620;
            if (isNarrowOuter)
            {
                LeftNavColumn.Width = new GridLength(0);
                Grid.SetRow(SectionNavContainer, 0);
                Grid.SetColumn(SectionNavContainer, 0);
                Grid.SetColumnSpan(SectionNavContainer, 2);
                SectionNavContainer.BorderThickness = new Thickness(0, 0, 0, 1);
                SectionNavContainer.Padding = new Thickness(10, 8, 10, 6);
                SectionNavHeader.Visibility = Visibility.Collapsed;
                SectionNavList.Tag = "Compact";
                SectionNavList.ItemsPanel = (ItemsPanelTemplate)FindResource("HorizontalNavPanel");

                Grid.SetRow(SectionContentArea, 1);
                Grid.SetColumn(SectionContentArea, 0);
                Grid.SetColumnSpan(SectionContentArea, 2);
            }
            else
            {
                LeftNavColumn.Width = new GridLength(width >= 820 ? 176 : 150);
                Grid.SetRow(SectionNavContainer, 1);
                Grid.SetColumn(SectionNavContainer, 0);
                Grid.SetColumnSpan(SectionNavContainer, 1);
                SectionNavContainer.BorderThickness = new Thickness(0, 0, 1, 0);
                SectionNavContainer.Padding = new Thickness(10, 12, 10, 12);
                SectionNavHeader.Visibility = Visibility.Visible;
                SectionNavList.Tag = "Wide";
                SectionNavList.ItemsPanel = (ItemsPanelTemplate)FindResource("VerticalNavPanel");

                Grid.SetRow(SectionContentArea, 1);
                Grid.SetColumn(SectionContentArea, 1);
                Grid.SetColumnSpan(SectionContentArea, 1);
            }

            // 2. 内层「供应商列表 + 表单」：宽屏 (>=860) 左右并排，中小屏 (<860) 自动切为上下布局避免挤压表单
            var isCompactProvider = width < 860;
            if (isCompactProvider)
            {
                LeftProviderColumn.Width = new GridLength(0);
                Grid.SetRow(ProviderListPanel, 0);
                Grid.SetColumn(ProviderListPanel, 0);
                Grid.SetColumnSpan(ProviderListPanel, 2);
                ProviderListPanel.BorderThickness = new Thickness(0, 0, 0, 1);
                ProviderListPanel.MaxHeight = 156;

                Grid.SetRow(ProviderFormPanel, 1);
                Grid.SetColumn(ProviderFormPanel, 0);
                Grid.SetColumnSpan(ProviderFormPanel, 2);
            }
            else
            {
                LeftProviderColumn.Width = new GridLength(204);
                Grid.SetRow(ProviderListPanel, 1);
                Grid.SetColumn(ProviderListPanel, 0);
                Grid.SetColumnSpan(ProviderListPanel, 1);
                ProviderListPanel.BorderThickness = new Thickness(0, 0, 1, 0);
                ProviderListPanel.MaxHeight = double.PositiveInfinity;

                Grid.SetRow(ProviderFormPanel, 1);
                Grid.SetColumn(ProviderFormPanel, 1);
                Grid.SetColumnSpan(ProviderFormPanel, 1);
            }

            // 3. 通用设置明暗模式与 UI 风格卡片响应式列数
            ColorModeGrid.Columns = width < 560 ? 1 : 3;
            UiStyleGrid.Columns = width < 500 ? 1 : 2;
        }
    }
}
