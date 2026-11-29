using System;
using System.Windows;
using System.Windows.Controls;
using SecShot.ViewModels;

namespace SecShot
{
    public partial class MainWindow : Window
    {
        private const double NarrowWidthThreshold = 900.0;

        public MainWindow()
        {
            InitializeComponent();

            var viewModel = new MainViewModel();
            DataContext = viewModel;

            SizeChanged += OnWindowSizeChanged;
            UpdateResponsiveLayout(ActualWidth);
            Loaded += (s, e) => App.LogStartup("MainWindow загружен, DataContext=" + (DataContext == null ? "null" : DataContext.GetType().Name));

            // поддержка пакетного запуска: --video ... --output ... --start ... --end ... --autorun
            viewModel.ApplyCommandLineArgs(Environment.GetCommandLineArgs());
        }

        /// <summary>
        /// При недостаточной ширине две панели перестраиваются вертикально,
        /// чтобы элементы управления не обрезались.
        /// </summary>
        private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
        {
            UpdateResponsiveLayout(e.NewSize.Width);
        }

        private void UpdateResponsiveLayout(double width)
        {
            bool narrow = width < NarrowWidthThreshold;

            if (narrow)
            {
                LeftColumn.Width = new GridLength(1, GridUnitType.Star);
                GapColumn.Width = new GridLength(0);
                RightColumn.Width = new GridLength(0);
                SecondRow.Height = new GridLength(16);

                Grid.SetColumn(SessionPanel, 0);
                Grid.SetRow(SessionPanel, 1);
            }
            else
            {
                LeftColumn.Width = new GridLength(11, GridUnitType.Star);
                GapColumn.Width = new GridLength(16);
                RightColumn.Width = new GridLength(12, GridUnitType.Star);
                SecondRow.Height = new GridLength(0);

                Grid.SetColumn(SessionPanel, 2);
                Grid.SetRow(SessionPanel, 0);
            }
        }
    }
}
