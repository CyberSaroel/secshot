using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using SecShot.Helpers;
using SecShot.Models;
using SecShot.Services;

namespace SecShot.ViewModels
{
    /// <summary>
    /// Главная модель представления SecShot.
    /// </summary>
    public sealed class MainViewModel : ObservableObject
    {
        private const int MaxLogLines = 500;

        /// <summary>Кисти статуса (создаются один раз и замораживаются).</summary>
        private static readonly Brush IdleBrush = CreateBrush(0x5C, 0x6B, 0x73);
        private static readonly Brush BusyBrush = CreateBrush(0x00, 0xE5, 0xFF);
        private static readonly Brush PausedBrush = CreateBrush(0xFF, 0xFC, 0xEE);
        private static readonly Brush ErrorBrush = CreateBrush(0xFF, 0x2A, 0x6D);
        private static readonly Brush DoneBrush = CreateBrush(0xF0, 0xF4, 0xF7);

        private static Brush CreateBrush(byte r, byte g, byte b)
        {
            SolidColorBrush brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        private string _videoPath;
        private string _outputDirectory;
        private string _startTimeText = "00:00:00";
        private string _endTimeText = "00:00:10";
        private bool _fromStart;
        private bool _toEnd;
        private bool _isBusy;
        private bool _isPaused;
        private string _statusText = "Готов к работе";
        private string _summaryText = "Видео не выбрано.";
        private double _progressPercent;
        private string _logText = string.Empty;
        private int _durationSeconds;
        private bool _lastRunFailed;
        private bool _lastRunCompleted;

        private CancellationTokenSource _cancellation;
        private ExtractionControl _control;

        public MainViewModel()
        {
            PickVideoCommand = new RelayCommand(PickVideo);
            PickFolderCommand = new RelayCommand(PickFolder);
            OpenFolderCommand = new RelayCommand(OpenFolder);
            StartCommand = new RelayCommand(Start, CanStart);
            PauseCommand = new RelayCommand(TogglePause, CanPause);
            StopCommand = new RelayCommand(Stop, CanStop);
            ClearLogCommand = new RelayCommand(ClearLog);

            Log("SecShot готов к работе. Выберите видео и папку для кадров.");
        }

        // ================= Команды =================

        public RelayCommand PickVideoCommand { get; private set; }
        public RelayCommand PickFolderCommand { get; private set; }
        public RelayCommand OpenFolderCommand { get; private set; }
        public RelayCommand StartCommand { get; private set; }
        public RelayCommand PauseCommand { get; private set; }
        public RelayCommand StopCommand { get; private set; }
        public RelayCommand ClearLogCommand { get; private set; }

        // ================= Свойства =================

        public string VideoPath
        {
            get { return _videoPath; }
            private set
            {
                if (SetProperty(ref _videoPath, value))
                {
                    OnPropertyChanged("VideoPathText");
                    UpdateSummary();
                }
            }
        }

        public string VideoPathText
        {
            get
            {
                return string.IsNullOrEmpty(_videoPath) ? "Видео не выбрано" : _videoPath;
            }
        }

        public string OutputDirectory
        {
            get { return _outputDirectory; }
            private set
            {
                if (SetProperty(ref _outputDirectory, value))
                {
                    OnPropertyChanged("OutputDirectoryText");
                    UpdateSummary();
                }
            }
        }

        public string OutputDirectoryText
        {
            get
            {
                return string.IsNullOrEmpty(_outputDirectory) ? "Папка не выбрана" : _outputDirectory;
            }
        }

        public string StartTimeText
        {
            get { return _startTimeText; }
            set
            {
                if (SetProperty(ref _startTimeText, value))
                {
                    UpdateSummary();
                }
            }
        }

        public string EndTimeText
        {
            get { return _endTimeText; }
            set
            {
                if (SetProperty(ref _endTimeText, value))
                {
                    UpdateSummary();
                }
            }
        }

        public bool FromStart
        {
            get { return _fromStart; }
            set
            {
                if (SetProperty(ref _fromStart, value))
                {
                    UpdateSummary();
                }
            }
        }

        public bool ToEnd
        {
            get { return _toEnd; }
            set
            {
                if (SetProperty(ref _toEnd, value))
                {
                    UpdateSummary();
                }
            }
        }

        public bool IsBusy
        {
            get { return _isBusy; }
            private set
            {
                if (SetProperty(ref _isBusy, value))
                {
                    OnPropertyChanged("StatusBrush");
                    RaiseCommandStates();
                }
            }
        }

        public bool IsPaused
        {
            get { return _isPaused; }
            private set
            {
                if (SetProperty(ref _isPaused, value))
                {
                    OnPropertyChanged("StatusBrush");
                    RaiseCommandStates();
                }
            }
        }

        public string StatusText
        {
            get { return _statusText; }
            private set { SetProperty(ref _statusText, value); }
        }

        public string SummaryText
        {
            get { return _summaryText; }
            private set { SetProperty(ref _summaryText, value); }
        }

        public double ProgressPercent
        {
            get { return _progressPercent; }
            private set { SetProperty(ref _progressPercent, value); }
        }

        public string LogText
        {
            get { return _logText; }
            private set { SetProperty(ref _logText, value); }
        }

        /// <summary>Цвет строки статуса.</summary>
        public Brush StatusBrush
        {
            get
            {
                if (IsPaused)
                {
                    return PausedBrush;
                }

                if (IsBusy)
                {
                    return BusyBrush;
                }

                return _lastRunFailed ? ErrorBrush : (_lastRunCompleted ? DoneBrush : IdleBrush);
            }
        }

        // ================= Действия =================

        /// <summary>
        /// Принимает ли параметр путь к файлу/папке.
        /// </summary>
        private static bool IsPathOption(string key)
        {
            return key == "--video" || key == "--output";
        }

        /// <summary>
        /// Существует ли путь (файл или папка).
        /// </summary>
        private static bool PathExists(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            try
            {
                return File.Exists(path) || Directory.Exists(path);
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>
        /// Разбор аргументов командной строки:
        /// --video "путь" --output "папка" --start ЧЧ:ММ:СС --end ЧЧ:ММ:СС --autorun
        /// </summary>
        public void ApplyCommandLineArgs(string[] args)
        {
            if (args == null || args.Length == 0)
            {
                return;
            }

            bool autoRun = false;

            for (int i = 0; i < args.Length; i++)
            {
                string key = args[i];
                string value = null;

                if (key.StartsWith("--", StringComparison.Ordinal) && i + 1 < args.Length &&
                    !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    // значение может прийти в кавычках — снимаем их
                    value = args[i + 1].Trim().Trim('"');
                    i++;

                    // Путь с пробелами может прийти разбитым на несколько аргументов.
                    // Склеиваем их, пока не найдём существующий путь (или пока не закончимся).
                    if (IsPathOption(key) && !PathExists(value))
                    {
                        var parts = new System.Collections.Generic.List<string> { value };

                        while (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                        {
                            i++;
                            parts.Add(args[i].Trim().Trim('"'));

                            string candidate = string.Join(" ", parts.ToArray());
                            if (PathExists(candidate))
                            {
                                break;
                            }
                        }

                        value = string.Join(" ", parts.ToArray());
                    }
                }

                switch (key)
                {
                    case "--video":
                        if (value != null)
                        {
                            VideoPath = value;
                        }

                        break;

                    case "--output":
                        if (value != null)
                        {
                            OutputDirectory = value;
                        }

                        break;

                    case "--start":
                        if (value != null)
                        {
                            StartTimeText = value;
                        }

                        break;

                    case "--end":
                        if (value != null)
                        {
                            EndTimeText = value;
                        }

                        break;

                    case "--autorun":
                        autoRun = true;
                        break;
                }
            }

            if (!string.IsNullOrEmpty(VideoPath))
            {
                Log("Видео из командной строки: " + VideoPath);

                int duration = VideoService.GetDuration(VideoPath, Log);
                _durationSeconds = duration;

                if (duration > 0)
                {
                    Log("Длительность видео: " + TimeConverter.SecondsToHms(duration));
                }
            }

            if (!string.IsNullOrEmpty(OutputDirectory))
            {
                Log("Папка из командной строки: " + OutputDirectory);
            }

            UpdateSummary();

            if (autoRun)
            {
                Start();
            }
        }

        private void PickVideo()
        {
            string initial = string.IsNullOrEmpty(_videoPath) ? null : Path.GetDirectoryName(_videoPath);

            string picked = DialogService.PickVideoFile(initial);
            if (string.IsNullOrEmpty(picked))
            {
                return;
            }

            VideoPath = picked;
            Log("Выбрано видео: " + picked);

            _durationSeconds = 0;
            StatusText = "Определяю длительность видео…";

            int duration = 0;
            try
            {
                duration = VideoService.GetDuration(picked, Log);
            }
            catch (Exception ex)
            {
                Log("Не удалось определить длительность: " + ex.Message);
            }

            _durationSeconds = duration;

            if (duration > 0)
            {
                Log("Длительность видео: " + TimeConverter.SecondsToHms(duration));
                StatusText = "Готов к работе";

                if (!FromStart && !ToEnd)
                {
                    EndTimeText = TimeConverter.SecondsToHms(duration);
                }
            }
            else
            {
                StatusText = "Длительность неизвестна — укажите диапазон вручную";
            }

            UpdateSummary();
        }

        private void PickFolder()
        {
            string initial = string.IsNullOrEmpty(_outputDirectory) ? null : _outputDirectory;

            string picked = DialogService.PickFolder(initial);
            if (string.IsNullOrEmpty(picked))
            {
                return;
            }

            OutputDirectory = picked;
            Log("Выбрана папка: " + picked);
        }

        private void OpenFolder()
        {
            try
            {
                if (string.IsNullOrEmpty(_outputDirectory))
                {
                    StatusText = "Папка не выбрана";
                    return;
                }

                FileService.OpenFolderInExplorer(_outputDirectory);
            }
            catch (Exception ex)
            {
                StatusText = "Не удалось открыть папку: " + ex.Message;
                Log("Ошибка открытия папки: " + ex.Message);
            }
        }

        private bool CanStart()
        {
            return !IsBusy;
        }

        private bool CanPause()
        {
            return IsBusy;
        }

        private bool CanStop()
        {
            return IsBusy;
        }

        private void TogglePause()
        {
            if (_control == null)
            {
                return;
            }

            if (IsPaused)
            {
                _control.Resume();
                IsPaused = false;
                StatusText = "Продолжаю обработку…";
                Log("Продолжение");
            }
            else
            {
                _control.Pause();
                IsPaused = true;
                StatusText = "Пауза";
                Log("Пауза");
            }
        }

        private void Stop()
        {
            if (_cancellation == null)
            {
                return;
            }

            Log("Запрошена остановка…");

            if (_control != null && IsPaused)
            {
                // снимаем паузу, чтобы цикл заметил отмену
                _control.Resume();
                IsPaused = false;
            }

            try
            {
                _cancellation.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // уже отменён
            }
        }

        private async void Start()
        {
            if (IsBusy)
            {
                return;
            }

            int startSecond;
            int endSecond;
            string error;

            if (!TimeConverter.TryParseHms(StartTimeText, out startSecond, out error))
            {
                StatusText = "Ошибка в поле «Начало»: " + error;
                return;
            }

            if (!TimeConverter.TryParseHms(EndTimeText, out endSecond, out error))
            {
                StatusText = "Ошибка в поле «Конец»: " + error;
                return;
            }

            if (endSecond < startSecond)
            {
                StatusText = "«Конец» должен быть больше либо равен «Началу»";
                return;
            }

            if (string.IsNullOrEmpty(_videoPath) || !File.Exists(_videoPath))
            {
                StatusText = "Видеофайл не выбран или не найден";
                return;
            }

            if (string.IsNullOrEmpty(_outputDirectory))
            {
                StatusText = "Папка для кадров не выбрана";
                return;
            }

            var settings = new ExtractionSettings
            {
                VideoPath = _videoPath,
                OutputDirectory = _outputDirectory,
                StartSecond = startSecond,
                EndSecond = endSecond,
                FromStart = _fromStart,
                ToEnd = _toEnd,
                DurationSeconds = _durationSeconds
            };

            _cancellation = new CancellationTokenSource();
            _control = new ExtractionControl();

            IsBusy = true;
            IsPaused = false;
            ProgressPercent = 0;
            StatusText = "Обработка…";

            var progress = new Progress<ExtractionProgress>(p =>
            {
                double percent = p.Total > 0 ? (double)p.Done / p.Total * 100.0 : 0;
                ProgressPercent = percent;

                string eta = p.Eta > 0 ? TimeConverter.FormatElapsed(p.Eta) : "—";
                StatusText = string.Format(
                    "Кадр {0}/{1} ({2:0}%) — прошло {3}, осталось ~{4}",
                    p.Done, p.Total, percent,
                    TimeConverter.FormatElapsed(p.Elapsed), eta);
            });

            try
            {
                var extractor = new FrameExtractor(Log, progress);
                ExtractionResult result = await Task.Run(
                    () => extractor.Extract(settings, _control, _cancellation.Token));

                if (!result.Stopped)
                {
                    ProgressPercent = 100;
                }

                if (result.Failed)
                {
                    _lastRunFailed = true;
                    _lastRunCompleted = false;
                    StatusText = "Ошибка: " + result.Error;
                }
                else if (result.Stopped)
                {
                    _lastRunFailed = false;
                    _lastRunCompleted = true;
                    StatusText = string.Format(
                        "Остановлено. Сохранено кадров: {0} (время {1})",
                        result.Saved, TimeConverter.FormatElapsed(result.Elapsed));
                }
                else
                {
                    _lastRunFailed = false;
                    _lastRunCompleted = true;
                    StatusText = string.Format(
                        "Готово. Сохранено кадров: {0} за {1}",
                        result.Saved, TimeConverter.FormatElapsed(result.Elapsed));
                }

                OnPropertyChanged("StatusBrush");
            }
            catch (Exception ex)
            {
                StatusText = "Ошибка: " + ex.Message;
                Log("ИСКЛЮЧЕНИЕ: " + ex.Message);
            }
            finally
            {
                IsBusy = false;
                IsPaused = false;

                if (_control != null)
                {
                    _control.Dispose();
                    _control = null;
                }

                if (_cancellation != null)
                {
                    _cancellation.Dispose();
                    _cancellation = null;
                }

                RaiseCommandStates();
            }
        }

        private void ClearLog()
        {
            LogText = string.Empty;
            Log("Журнал очищен");
        }

        private void UpdateSummary()
        {
            var sb = new StringBuilder();
            sb.AppendLine("Видео: " + VideoPathText);
            sb.AppendLine("Папка: " + OutputDirectoryText);

            if (_durationSeconds > 0)
            {
                sb.AppendLine("Длительность: " + TimeConverter.SecondsToHms(_durationSeconds));
            }

            int startSecond;
            int endSecond;
            string error;

            if (TimeConverter.TryParseHms(StartTimeText, out startSecond, out error))
            {
                sb.AppendLine("Начало: " + TimeConverter.SecondsToHms(startSecond));
            }
            else
            {
                sb.AppendLine("Начало: ошибка ввода");
            }

            if (TimeConverter.TryParseHms(EndTimeText, out endSecond, out error))
            {
                sb.AppendLine("Конец: " + TimeConverter.SecondsToHms(endSecond));
            }
            else
            {
                sb.AppendLine("Конец: ошибка ввода");
            }

            if (startSecond <= endSecond && endSecond >= 0)
            {
                sb.AppendLine("Кадров к сохранению: " + (endSecond - startSecond + 1));
            }

            SummaryText = sb.ToString().TrimEnd();
        }

        /// <summary>Путь к файловому журналу (рядом с программой).</summary>
        public static string AppLogPath
        {
            get
            {
                return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app.log");
            }
        }

        /// <summary>
        /// Добавляет строку в журнал интерфейса.
        /// Вызывается и из фонового потока — поэтому переключаемся на поток UI.
        /// </summary>
        private void Log(string message)
        {
            string line = "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + message;

            var dispatcher = Application.Current != null ? Application.Current.Dispatcher : null;

            if (dispatcher != null && !dispatcher.CheckAccess())
            {
                dispatcher.BeginInvoke(new Action(() => AppendLogLine(line)));
                return;
            }

            AppendLogLine(line);
        }

        private void AppendLogLine(string line)
        {
            string text = LogText.Length == 0 ? line : LogText + Environment.NewLine + line;

            // не даём журналу расти бесконечно
            string[] lines = text.Split(new[] { Environment.NewLine }, StringSplitOptions.None);
            if (lines.Length > MaxLogLines)
            {
                text = string.Join(Environment.NewLine, lines, lines.Length - MaxLogLines, MaxLogLines);
            }

            LogText = text;

            // параллельный файловый журнал (как app.log в Python-версии)
            FileService.AppendLog(AppLogPath, line);
        }

        private void RaiseCommandStates()
        {
            StartCommand.RaiseCanExecuteChanged();
            PauseCommand.RaiseCanExecuteChanged();
            StopCommand.RaiseCanExecuteChanged();
        }
    }
}
