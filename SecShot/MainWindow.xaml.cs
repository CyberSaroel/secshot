using System;
using System.Windows;
using System.Windows.Controls;
using SecShot.ViewModels;

namespace SecShot
{
    public partial class MainWindow : Window
    {
        /// <summary>Ширина окна, ниже которой макет становится компактнее.</summary>
        private const double NarrowWidthThreshold = 900.0;

        /// <summary>Эталонная ширина макета. Viewbox масштабирует её под окно.</summary>
        private const double WideLayoutWidth = 1040.0;
        private const double NarrowLayoutWidth = 1040.0;

        private const double WideLogHeight = 170.0;
        private const double NarrowLogHeight = 110.0;

        private bool _isNarrow;
        private bool _initialized;

        public MainWindow()
        {
            InitializeComponent();

            var viewModel = new MainViewModel();
            DataContext = viewModel;

            SizeChanged += OnWindowSizeChanged;
            Loaded += (s, e) => App.LogStartup("MainWindow загружен, DataContext=" + (DataContext == null ? "null" : DataContext.GetType().Name));

            // поддержка пакетного запуска: --video ... --output ... --start ... --end ... --autorun
            viewModel.ApplyCommandLineArgs(Environment.GetCommandLineArgs());
        }

        /// <summary>
        /// Адаптация макета под текущий размер окна.
        /// Основную работу делает Viewbox: он масштабирует весь макет целиком,
        /// поэтому полосы прокрутки не появляются ни при каких размерах.
        /// Здесь мы лишь подстраиваем высоту поля журнала, чтобы
        /// содержимое компактнее укладывалось в невысокое окно.
        /// </summary>
        private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
        {
            UpdateResponsiveLayout(e.NewSize.Width);
        }

        private void UpdateResponsiveLayout(double width)
        {
            bool narrow = width > 0 && width < NarrowWidthThreshold;

            if (_initialized && narrow == _isNarrow)
            {
                return;
            }

            _initialized = true;
            _isNarrow = narrow;

            // Панели всегда расположены в две колонки: при равномерном
            // масштабировании такой макет заполняет окно наилучшим образом.
            LeftColumn.Width = new GridLength(11, GridUnitType.Star);
            GapColumn.Width = new GridLength(16);
            RightColumn.Width = new GridLength(12, GridUnitType.Star);

            Grid.SetColumn(SessionPanel, 2);
            Grid.SetRow(SessionPanel, 0);
            Grid.SetRowSpan(SessionPanel, 3);

            RootLayout.Width = narrow ? NarrowLayoutWidth : WideLayoutWidth;
            LogBox.Height = narrow ? NarrowLogHeight : WideLogHeight;

            UpdateLayout();
        }
    }
}
