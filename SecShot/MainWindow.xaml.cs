using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using OpenCvSharp;

// Явные алиасы: в OpenCvSharp есть свои Window/Point/Size, которые конфликтуют с WPF.
using Mat = OpenCvSharp.Mat;
using VideoCapture = OpenCvSharp.VideoCapture;
using VideoCaptureProperties = OpenCvSharp.VideoCaptureProperties;
using Cv2 = OpenCvSharp.Cv2;
using Scalar = OpenCvSharp.Scalar;
using HersheyFonts = OpenCvSharp.HersheyFonts;
using LineTypes = OpenCvSharp.LineTypes;

namespace SecShot
{
    /// <summary>
    /// SecShot — извлечение кадров из видео каждую секунду.
    /// Вся логика приложения находится здесь: отдельных слоёв и MVVM нет.
    /// </summary>
    public partial class MainWindow : System.Windows.Window
    {
        // ================= Константы =================

        /// <summary>Ширина окна, ниже которой лог становится компактнее.</summary>
        private const double NarrowWidthThreshold = 900.0;

        private const double LayoutWidth = 1040.0;
        private const double WideLogHeight = 170.0;
        private const double NarrowLogHeight = 110.0;

        /// <summary>Максимум строк в журнале интерфейса.</summary>
        private const int MaxLogLines = 500;

        // ================= Состояние =================

        private string _videoPath;
        private string _outputDirectory;
        private int _durationSeconds;

        private bool _isBusy;
        private bool _isPaused;
        private bool _lastRunFailed;
        private bool _lastRunCompleted;
        private bool _initialized;
        private bool _isNarrow;

        private CancellationTokenSource _cancellation;
        private PauseGate _pauseGate;

        private static readonly Brush IdleBrush = CreateBrush(0x5C, 0x6B, 0x73);
        private static readonly Brush BusyBrush = CreateBrush(0x00, 0xE5, 0xFF);
        private static readonly Brush PausedBrush = CreateBrush(0xFF, 0xFC, 0xEE);
        private static readonly Brush ErrorBrush = CreateBrush(0xFF, 0x2A, 0x6D);
        private static readonly Brush DoneBrush = CreateBrush(0xF0, 0xF4, 0xF7);

        public MainWindow()
        {
            InitializeComponent();

            PreviewKeyDown += OnPreviewKeyDown;
            SizeChanged += OnWindowSizeChanged;
            Loaded += OnWindowLoaded;

            ApplyCommandLineArgs(Environment.GetCommandLineArgs());
        }

        /// <summary>
        /// После полной загрузки окна: обновляем сводку и пишем приветствие в журнал.
        /// </summary>
        private void OnWindowLoaded(object sender, RoutedEventArgs e)
        {
            UpdateSummary();

            if (LogBox != null && LogBox.Text.Length == 0)
            {
                Log("SecShot готов к работе. Выберите видео и папку для кадров.");
            }
        }

        private static Brush CreateBrush(byte r, byte g, byte b)
        {
            SolidColorBrush brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
        }

        // ================= Время (статические помощники) =================

        /// <summary>
        /// Разбирает строку вида ЧЧ:ММ:СС в количество секунд.
        /// Часы могут содержать больше двух цифр, минуты и секунды — только 00–59.
        /// </summary>
        public static bool TryParseHms(string text, out int seconds, out string error)
        {
            seconds = 0;
            error = null;

            if (string.IsNullOrWhiteSpace(text))
            {
                error = "Время должно быть в формате ЧЧ:ММ:СС";
                return false;
            }

            string[] parts = text.Trim().Split(':');
            if (parts.Length != 3)
            {
                error = "Время должно быть в формате ЧЧ:ММ:СС";
                return false;
            }

            int[] values = new int[3];
            for (int i = 0; i < 3; i++)
            {
                string part = parts[i].Trim();
                if (part.Length == 0 || !int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out values[i]) || values[i] < 0)
                {
                    error = "Время должно быть в формате ЧЧ:ММ:СС";
                    return false;
                }
            }

            int hours = values[0];
            int minutes = values[1];
            int secs = values[2];

            if (minutes > 59 || secs > 59)
            {
                error = "Минуты и секунды должны быть в диапазоне 00–59";
                return false;
            }

            try
            {
                seconds = checked(hours * 3600 + minutes * 60 + secs);
            }
            catch (OverflowException)
            {
                error = "Указан слишком большой промежуток времени";
                return false;
            }

            return true;
        }

        /// <summary>ЧЧ:ММ:СС для подписи на кадре.</summary>
        public static string SecondsToHms(int seconds)
        {
            if (seconds < 0)
            {
                seconds = 0;
            }

            int hours = seconds / 3600;
            int minutes = (seconds % 3600) / 60;
            int secs = seconds % 60;

            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}", hours, minutes, secs);
        }

        /// <summary>ЧЧ-ММ-СС для имени файла (двоеточие в Windows запрещено).</summary>
        public static string SecondsToFileName(int seconds)
        {
            if (seconds < 0)
            {
                seconds = 0;
            }

            int hours = seconds / 3600;
            int minutes = (seconds % 3600) / 60;
            int secs = seconds % 60;

            return string.Format(CultureInfo.InvariantCulture, "{0:00}-{1:00}-{2:00}", hours, minutes, secs);
        }

        /// <summary>Формат «мм:сс» либо «ч:мм:сс» для прошедшего/оставшегося времени.</summary>
        public static string FormatElapsed(double seconds)
        {
            if (seconds < 0 || double.IsNaN(seconds) || double.IsInfinity(seconds))
            {
                seconds = 0;
            }

            long total = (long)Math.Floor(seconds);
            long hours = total / 3600;
            long minutes = (total % 3600) / 60;
            long secs = total % 60;

            return hours > 0
                ? string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", hours, minutes, secs)
                : string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", minutes, secs);
        }

        // ================= Журнал =================

        /// <summary>Путь к файловому журналу (рядом с программой).</summary>
        public static string AppLogPath
        {
            get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "app.log"); }
        }

        /// <summary>
        /// Добавляет строку в журнал интерфейса.
        /// Вызывается и из фонового потока — поэтому переключаемся на поток UI.
        /// </summary>
        private void Log(string message)
        {
            string line = "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + message;

            Dispatcher dispatcher = Application.Current != null ? Application.Current.Dispatcher : null;

            if (dispatcher != null && !dispatcher.CheckAccess())
            {
                dispatcher.BeginInvoke(new Action<string>(AppendLogLine), line);
                return;
            }

            AppendLogLine(line);
        }

        private void AppendLogLine(string line)
        {
            if (LogBox == null)
            {
                return;
            }

            string text = LogBox.Text.Length == 0 ? line : LogBox.Text + Environment.NewLine + line;

            // не даём журналу расти бесконечно
            string[] lines = text.Split(new[] { Environment.NewLine }, StringSplitOptions.None);
            if (lines.Length > MaxLogLines)
            {
                text = string.Join(Environment.NewLine, lines, lines.Length - MaxLogLines, MaxLogLines);
            }

            LogBox.Text = text;
            LogBox.ScrollToEnd();

            // параллельный файловый журнал (как app.log в Python-версии)
            try
            {
                File.AppendAllText(AppLogPath, line + Environment.NewLine, new UTF8Encoding(false));
            }
            catch (Exception)
            {
                // Недоступность файла журнала не должна ломать обработку.
            }
        }

        // ================= Адаптивный макет =================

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

            RootLayout.Width = LayoutWidth;
            LogBox.Height = narrow ? NarrowLogHeight : WideLogHeight;

            UpdateLayout();
        }

        // ================= Работа с видео =================

        /// <summary>
        /// Проверяет, содержит ли путь только ASCII-символы.
        /// </summary>
        public static bool PathIsAscii(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return true;
            }

            foreach (char c in path)
            {
                if (c > 127)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// Открывает видеофайл. Если видеобэкенд не смог открыть путь с кириллицей —
        /// использует временную копию с ASCII-путём.
        /// Возвращает открытый capture; out-параметр содержит путь временной копии (или null).
        /// </summary>
        public static VideoCapture OpenVideo(string videoPath, Action<string> log, out string temporaryCopyPath)
        {
            temporaryCopyPath = null;

            VideoCapture capture = new VideoCapture();
            bool opened = false;

            try
            {
                opened = capture.Open(videoPath);
            }
            catch (Exception ex)
            {
                if (log != null)
                {
                    log("Ошибка открытия видео: " + ex.Message);
                }
            }

            if (!opened && !PathIsAscii(videoPath))
            {
                if (log != null)
                {
                    log("Путь к видео содержит русские буквы — копирую во временный файл с латинским путём");
                }

                try
                {
                    string extension = Path.GetExtension(videoPath);
                    if (string.IsNullOrEmpty(extension))
                    {
                        extension = ".mp4";
                    }

                    temporaryCopyPath = Path.Combine(
                        Path.GetTempPath(),
                        "secshot_" + Guid.NewGuid().ToString("N") + extension);

                    File.Copy(videoPath, temporaryCopyPath, true);

                    if (log != null)
                    {
                        log("Временная ASCII-копия видео: " + temporaryCopyPath);
                    }

                    capture.Release();
                    capture.Dispose();
                    capture = new VideoCapture();
                    opened = capture.Open(temporaryCopyPath);
                }
                catch (Exception ex)
                {
                    if (log != null)
                    {
                        log("Не удалось скопировать видео во временный файл: " + ex.Message);
                    }
                }
            }

            if (!opened || !capture.IsOpened())
            {
                DeleteTemporaryCopy(temporaryCopyPath);
                capture.Dispose();

                throw new InvalidOperationException(
                    "Не удалось открыть видео. Возможно, на этом ПК нет кодеков/FFmpeg " +
                    "для OpenCV, либо путь к файлу недоступен.");
            }

            return capture;
        }

        /// <summary>Удаляет временную копию видео. Утечек быть не должно.</summary>
        public static void DeleteTemporaryCopy(string path)
        {
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            try
            {
                if (File.Exists(path))
                {
                    File.Delete(path);
                }
            }
            catch (Exception)
            {
                // временный файл может быть уже удалён или занят — не критично
            }
        }

        /// <summary>Имя видеобэкенда (для журнала).</summary>
        private static string GetBackendName(VideoCapture capture)
        {
            try
            {
                return capture.GetBackendName();
            }
            catch (Exception)
            {
                return "?";
            }
        }

        /// <summary>
        /// Определяет длительность видео в целых секундах.
        /// 0 — если определить не удалось.
        /// </summary>
        public static int GetDuration(string videoPath, Action<string> log)
        {
            VideoCapture capture = null;
            string temporaryCopy = null;

            try
            {
                capture = OpenVideo(videoPath, null, out temporaryCopy);

                double fps = capture.Get(VideoCaptureProperties.Fps);
                double totalFrames = capture.Get(VideoCaptureProperties.FrameCount);

                if (fps <= 0 || double.IsNaN(fps) || double.IsInfinity(fps))
                {
                    fps = 25;
                    if (log != null)
                    {
                        log("fps не определён — беру 25 по умолчанию");
                    }
                }

                double duration;

                if (totalFrames > 0 && !double.IsNaN(totalFrames) && !double.IsInfinity(totalFrames))
                {
                    duration = totalFrames / fps;
                }
                else
                {
                    try
                    {
                        capture.Set(VideoCaptureProperties.PosAviRatio, 1.0);
                        duration = capture.Get(VideoCaptureProperties.PosMsec) / 1000.0;
                        capture.Set(VideoCaptureProperties.PosMsec, 0);
                    }
                    catch (Exception)
                    {
                        duration = 0;
                    }

                    if (log != null)
                    {
                        log("Кол-во кадров неизвестно — длительность по времени: " + duration.ToString("0.0") + " c");
                    }
                }

                return duration > 0 ? (int)duration : 0;
            }
            catch (Exception ex)
            {
                if (log != null)
                {
                    log("Ошибка при определении длительности: " + ex.Message);
                }

                return 0;
            }
            finally
            {
                if (capture != null)
                {
                    try
                    {
                        capture.Release();
                    }
                    catch (Exception)
                    {
                        // освобождение ресурсов не должно бросать исключений
                    }

                    capture.Dispose();
                }

                DeleteTemporaryCopy(temporaryCopy);
            }
        }

        // ================= Работа с файлами =================

        /// <summary>
        /// Создаёт папку (если нужно) и проверяет, что в неё реально можно писать.
        /// </summary>
        public static void EnsureWritableDirectory(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                throw new IOException("Не выбрана папка сохранения");
            }

            Directory.CreateDirectory(directory);

            string testPath = Path.Combine(directory, "_frame_extract_test.tmp");
            try
            {
                File.WriteAllBytes(testPath, new byte[] { (byte)'o', (byte)'k' });
                File.Delete(testPath);
            }
            catch (Exception ex)
            {
                throw new IOException("Нет доступа на запись в папку: " + directory + " (" + ex.Message + ")");
            }
        }

        /// <summary>
        /// Сохраняет кадр в JPG. Кодируем кадр в память и пишем файл сами —
        /// так работают пути с кириллицей на Windows.
        /// </summary>
        public static bool SaveJpegUnicode(string path, Mat frame)
        {
            try
            {
                byte[] buffer;
                Cv2.ImEncode(".jpg", frame, out buffer, new int[0]);

                if (buffer == null || buffer.Length == 0)
                {
                    return false;
                }

                File.WriteAllBytes(path, buffer);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Открывает папку в Проводнике Windows.</summary>
        public static void OpenFolderInExplorer(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                throw new IOException("Папка не выбрана");
            }

            Process.Start("explorer.exe", "\"" + directory + "\"");
        }

        // ================= Извлечение кадров =================

        /// <summary>
        /// Рисует подпись вида ЧЧ:ММ:СС-ЧЧ:ММ:СС в левом нижнем углу кадра:
        /// чёрная обводка + белый текст, чтобы читалось на любом фоне.
        /// </summary>
        public static void DrawTimestamp(Mat frame, int second)
        {
            if (frame == null || frame.Empty())
            {
                return;
            }

            const double fontScale = 0.9;
            const int textThickness = 2;
            const int outlineThickness = textThickness + 3;
            const int textX = 12;
            const int textOffsetFromBottom = 15;

            string text = SecondsToHms(second) + "-" + SecondsToHms(second + 1);
            int height = frame.Height;
            var origin = new OpenCvSharp.Point(textX, height - textOffsetFromBottom);

            Cv2.PutText(frame, text, origin, HersheyFonts.HersheySimplex, fontScale,
                Scalar.Black, outlineThickness, LineTypes.AntiAlias);

            Cv2.PutText(frame, text, origin, HersheyFonts.HersheySimplex, fontScale,
                Scalar.White, textThickness, LineTypes.AntiAlias);
        }

        /// <summary>
        /// Основной цикл извлечения: по одному кадру на каждую целую секунду.
        /// Выполняется в фоновом потоке.
        /// </summary>
        public static FrameExtractionResult ExtractFrames(
            string videoPath,
            string outputDirectory,
            int startSecond,
            int endSecond,
            bool fromStart,
            bool toEnd,
            Action<string> log,
            IProgress<ExtractionProgressInfo> progress,
            PauseGate gate,
            CancellationToken token)
        {
            if (log == null)
            {
                log = delegate { };
            }

            var result = new FrameExtractionResult();
            var stopwatch = Stopwatch.StartNew();
            VideoCapture capture = null;
            string temporaryCopy = null;

            try
            {
                log("OpenCV версия: " + GetOpenCvVersion());
                log("=== Старт ===");
                log("Видео: " + videoPath);
                log("Папка: " + outputDirectory);

                capture = OpenVideo(videoPath, log, out temporaryCopy);

                string backend = GetBackendName(capture);
                double fps = capture.Get(VideoCaptureProperties.Fps);
                double totalFrames = capture.Get(VideoCaptureProperties.FrameCount);
                int width = (int)capture.Get(VideoCaptureProperties.FrameWidth);
                int height = (int)capture.Get(VideoCaptureProperties.FrameHeight);

                log("Бэкенд: " + backend + ", fps=" + fps + ", кадров=" + totalFrames + ", размер=" + width + "x" + height);

                if (fps <= 0 || double.IsNaN(fps) || double.IsInfinity(fps))
                {
                    fps = 25;
                    log("fps не определён — беру 25 по умолчанию");
                }

                double duration;

                if (totalFrames > 0 && !double.IsNaN(totalFrames) && !double.IsInfinity(totalFrames))
                {
                    duration = totalFrames / fps;
                }
                else
                {
                    try
                    {
                        capture.Set(VideoCaptureProperties.PosAviRatio, 1.0);
                        duration = capture.Get(VideoCaptureProperties.PosMsec) / 1000.0;
                        capture.Set(VideoCaptureProperties.PosMsec, 0);
                    }
                    catch (Exception)
                    {
                        duration = 0;
                    }

                    log("Кол-во кадров неизвестно — длительность по времени: " + duration.ToString("0.0") + " c");
                }

                int lastSecond = duration > 0 ? (int)duration : 0;

                if (fromStart)
                {
                    startSecond = 0;
                }

                if (toEnd && lastSecond > 0)
                {
                    endSecond = lastSecond;
                }

                startSecond = Math.Max(0, startSecond);

                if (lastSecond > 0)
                {
                    endSecond = Math.Min(endSecond, lastSecond);
                }

                if (lastSecond <= 0)
                {
                    throw new InvalidOperationException(
                        "Не удалось определить длительность видео — невозможно выбрать диапазон кадров. " +
                        "Укажите диапазон вручную или используйте другой видеофайл.");
                }

                if (endSecond < startSecond)
                {
                    throw new InvalidOperationException(
                        "Некорректный диапазон: «Конец» должен быть больше либо равен «Началу».");
                }

                log("Диапазон: " + startSecond + ".." + endSecond + " c (последняя секунда ~" + lastSecond + ")");

                EnsureWritableDirectory(outputDirectory);

                int saved = 0;
                int readFail = 0;
                int writeFail = 0;
                bool stopped = false;

                // +1 => конечная секунда тоже попадает в диапазон
                int total = Math.Max(endSecond - startSecond + 1, 1);

                using (var frame = new Mat())
                {
                    for (int i = 0; i < total; i++)
                    {
                        int second = startSecond + i;

                        // СТОП
                        if (token.IsCancellationRequested)
                        {
                            stopped = true;
                            log("Остановлено пользователем");
                            break;
                        }

                        // ПАУЗА
                        if (gate != null && !gate.WaitWhilePaused(token))
                        {
                            stopped = true;
                            log("Остановлено пользователем");
                            break;
                        }

                        bool readOk = false;

                        try
                        {
                            capture.Set(VideoCaptureProperties.PosMsec, second * 1000);
                            readOk = capture.Read(frame);
                        }
                        catch (Exception ex)
                        {
                            log("[" + SecondsToHms(second) + "] ошибка чтения кадра: " + ex.Message);
                            readOk = false;
                        }

                        if (!readOk || frame.Empty())
                        {
                            readFail++;
                            log("[" + SecondsToHms(second) + "] кадр не прочитан (декодер не отдал картинку)");
                        }
                        else
                        {
                            DrawTimestamp(frame, second);

                            string filename = Path.Combine(
                                outputDirectory,
                                SecondsToFileName(second) + ".jpg");

                            if (SaveJpegUnicode(filename, frame))
                            {
                                saved++;
                            }
                            else
                            {
                                writeFail++;
                                log("[" + SecondsToHms(second) + "] не удалось записать файл: " + filename);
                            }
                        }

                        ReportProgress(progress, i + 1, total, second, stopwatch);
                    }
                }

                result.Saved = saved;
                result.ReadFailed = readFail;
                result.WriteFailed = writeFail;
                result.Stopped = stopped;

                string statusNote = stopped ? " (остановлено)" : string.Empty;
                log("ИТОГ: сохранено=" + saved + ", не прочитано=" + readFail + ", не записано=" + writeFail + statusNote);

                if (saved == 0 && readFail > 0 && writeFail == 0)
                {
                    log("Диагноз: видео не декодируется на этом ПК (нет FFmpeg/кодеков в сборке).");
                }
                else if (saved == 0 && writeFail > 0)
                {
                    log("Диагноз: не получается записать файлы (путь/права/кириллица).");
                }

                if (saved == 0 && !stopped)
                {
                    log("ВНИМАНИЕ: не сохранено ни одного кадра — смотри журнал выше.");
                }

                return result;
            }
            catch (OperationCanceledException)
            {
                result.Stopped = true;
                result.Elapsed = stopwatch.Elapsed.TotalSeconds;
                log("Остановлено пользователем");
                return result;
            }
            catch (Exception ex)
            {
                result.Error = ex.Message;
                result.Stopped = true;
                result.Elapsed = stopwatch.Elapsed.TotalSeconds;
                log("ОШИБКА: " + ex.Message);
                return result;
            }
            finally
            {
                if (capture != null)
                {
                    try
                    {
                        capture.Release();
                    }
                    catch (Exception)
                    {
                        // освобождение ресурсов не должно бросать исключений
                    }

                    capture.Dispose();
                }

                DeleteTemporaryCopy(temporaryCopy);

                result.Elapsed = stopwatch.Elapsed.TotalSeconds;
            }
        }

        private static void ReportProgress(IProgress<ExtractionProgressInfo> progress, int done, int total, int second, Stopwatch stopwatch)
        {
            if (progress == null)
            {
                return;
            }

            double elapsed = stopwatch.Elapsed.TotalSeconds;
            double eta = done > 0 ? (elapsed / done * (total - done)) : 0;

            progress.Report(new ExtractionProgressInfo
            {
                Done = done,
                Total = total,
                Elapsed = elapsed,
                Eta = eta,
                CurrentSecond = second
            });
        }

        /// <summary>Версия OpenCV для журнала.</summary>
        public static string GetOpenCvVersion()
        {
            try
            {
                return Cv2.GetVersionString();
            }
            catch (Exception)
            {
                return "?";
            }
        }

        // ================= Результаты и прогресс =================

        /// <summary>Итог извлечения кадров.</summary>
        public sealed class FrameExtractionResult
        {
            public int Saved { get; set; }
            public int ReadFailed { get; set; }
            public int WriteFailed { get; set; }
            public bool Stopped { get; set; }
            public string Error { get; set; }
            public double Elapsed { get; set; }

            public bool Failed
            {
                get { return !string.IsNullOrEmpty(Error); }
            }
        }

        /// <summary>Прогресс извлечения (одна секунда = один кадр).</summary>
        public sealed class ExtractionProgressInfo
        {
            public int Done { get; set; }
            public int Total { get; set; }
            public double Elapsed { get; set; }
            public double Eta { get; set; }
            public int CurrentSecond { get; set; }
        }

        /// <summary>
        /// Управление паузой и остановкой фоновой операции извлечения.
        /// </summary>
        public sealed class PauseGate : IDisposable
        {
            private readonly ManualResetEventSlim _resumeGate = new ManualResetEventSlim(true);

            public bool IsPaused { get; private set; }

            public void Pause()
            {
                IsPaused = true;
                _resumeGate.Reset();
            }

            public void Resume()
            {
                IsPaused = false;
                _resumeGate.Set();
            }

            /// <summary>
            /// Ожидает снятия паузы. Возвращает false, если операцию надо прервать.
            /// </summary>
            public bool WaitWhilePaused(CancellationToken token)
            {
                while (!_resumeGate.Wait(100, token))
                {
                    if (token.IsCancellationRequested)
                    {
                        return false;
                    }
                }

                return true;
            }

            public void Dispose()
            {
                _resumeGate.Dispose();
            }
        }

        // ================= Обработчики интерфейса =================

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Enter && !_isBusy)
            {
                e.Handled = true;
                OnStartClick(this, null);
            }
        }

        private void OnPickVideoClick(object sender, RoutedEventArgs e)
        {
            string initial = string.IsNullOrEmpty(_videoPath) ? null : Path.GetDirectoryName(_videoPath);

            using (var dialog = new System.Windows.Forms.OpenFileDialog())
            {
                dialog.Title = "Выберите видеофайл";
                dialog.Filter =
                    "Видео (*.mp4;*.avi;*.mkv;*.mov;*.wmv;*.flv;*.webm;*.m4v;*.mpeg;*.mpg;*.3gp;*.ts)|" +
                    "*.mp4;*.avi;*.mkv;*.mov;*.wmv;*.flv;*.webm;*.m4v;*.mpeg;*.mpg;*.3gp;*.ts|" +
                    "Все файлы (*.*)|*.*";

                if (!string.IsNullOrWhiteSpace(initial) && Directory.Exists(initial))
                {
                    dialog.InitialDirectory = initial;
                }

                if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK)
                {
                    return;
                }

                _videoPath = dialog.FileName;
            }

            VideoPathLabel.Text = _videoPath;
            Log("Выбрано видео: " + _videoPath);

            _durationSeconds = 0;
            SetStatus("Определяю длительность видео…");

            int duration = 0;
            try
            {
                duration = GetDuration(_videoPath, Log);
            }
            catch (Exception ex)
            {
                Log("Не удалось определить длительность: " + ex.Message);
            }

            _durationSeconds = duration;

            if (duration > 0)
            {
                Log("Длительность видео: " + SecondsToHms(duration));
                SetStatus("Готов к работе");

                if (!(FromStartCheck.IsChecked == true) && !(ToEndCheck.IsChecked == true))
                {
                    EndTimeBox.Text = SecondsToHms(duration);
                }
            }
            else
            {
                SetStatus("Длительность неизвестна — укажите диапазон вручную");
            }

            UpdateSummary();
        }

        private void OnPickFolderClick(object sender, RoutedEventArgs e)
        {
            string initial = string.IsNullOrEmpty(_outputDirectory) ? null : _outputDirectory;

            using (var dialog = new System.Windows.Forms.FolderBrowserDialog())
            {
                dialog.Description = "Выберите папку для сохранения кадров";
                dialog.ShowNewFolderButton = true;

                if (!string.IsNullOrWhiteSpace(initial) && Directory.Exists(initial))
                {
                    dialog.SelectedPath = initial;
                }

                if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK)
                {
                    return;
                }

                _outputDirectory = dialog.SelectedPath;
            }

            FolderPathLabel.Text = _outputDirectory;
            Log("Выбрана папка: " + _outputDirectory);

            UpdateSummary();
        }

        private void OnOpenFolderClick(object sender, RoutedEventArgs e)
        {
            try
            {
                if (string.IsNullOrEmpty(_outputDirectory))
                {
                    SetStatus("Папка не выбрана");
                    return;
                }

                OpenFolderInExplorer(_outputDirectory);
            }
            catch (Exception ex)
            {
                SetStatus("Не удалось открыть папку: " + ex.Message);
                Log("Ошибка открытия папки: " + ex.Message);
            }
        }

        private void OnClearLogClick(object sender, RoutedEventArgs e)
        {
            LogBox.Text = string.Empty;
            Log("Журнал очищен");
        }

        private void OnTimeChanged(object sender, RoutedEventArgs e)
        {
            UpdateSummary();
        }

        private void OnTimeTextChanged(object sender, TextChangedEventArgs e)
        {
            UpdateSummary();
        }

        // ================= Запуск, пауза, остановка =================

        private async void OnStartClick(object sender, RoutedEventArgs e)
        {
            if (_isBusy)
            {
                return;
            }

            int startSecond;
            int endSecond;
            string error;

            if (!TryParseHms(StartTimeBox.Text, out startSecond, out error))
            {
                SetStatus("Ошибка в поле «Начало»: " + error);
                return;
            }

            if (!TryParseHms(EndTimeBox.Text, out endSecond, out error))
            {
                SetStatus("Ошибка в поле «Конец»: " + error);
                return;
            }

            if (endSecond < startSecond)
            {
                SetStatus("«Конец» должен быть больше либо равен «Началу»");
                return;
            }

            if (string.IsNullOrEmpty(_videoPath) || !File.Exists(_videoPath))
            {
                SetStatus("Видеофайл не выбран или не найден");
                return;
            }

            if (string.IsNullOrEmpty(_outputDirectory))
            {
                SetStatus("Папка для кадров не выбрана");
                return;
            }

            bool fromStart = FromStartCheck.IsChecked == true;
            bool toEnd = ToEndCheck.IsChecked == true;

            _cancellation = new CancellationTokenSource();
            _pauseGate = new PauseGate();

            _isBusy = true;
            _isPaused = false;
            ProgressBar.Value = 0;
            SetStatus("Обработка…");
            UpdateStatusBrush();

            var progress = new Progress<ExtractionProgressInfo>(p =>
            {
                double percent = p.Total > 0 ? (double)p.Done / p.Total * 100.0 : 0;
                ProgressBar.Value = percent;

                string eta = p.Eta > 0 ? FormatElapsed(p.Eta) : "—";
                SetStatus(string.Format(
                    "Кадр {0}/{1} ({2:0}%) — прошло {3}, осталось ~{4}",
                    p.Done, p.Total, percent,
                    FormatElapsed(p.Elapsed), eta));
            });

            try
            {
                FrameExtractionResult result = await Task.Run(() => ExtractFrames(
                    _videoPath,
                    _outputDirectory,
                    startSecond,
                    endSecond,
                    fromStart,
                    toEnd,
                    Log,
                    progress,
                    _pauseGate,
                    _cancellation.Token));

                if (!result.Stopped)
                {
                    ProgressBar.Value = 100;
                }

                if (result.Failed)
                {
                    _lastRunFailed = true;
                    _lastRunCompleted = false;
                    SetStatus("Ошибка: " + result.Error);
                }
                else if (result.Stopped)
                {
                    _lastRunFailed = false;
                    _lastRunCompleted = true;
                    SetStatus(string.Format(
                        "Остановлено. Сохранено кадров: {0} (время {1})",
                        result.Saved, FormatElapsed(result.Elapsed)));
                }
                else
                {
                    _lastRunFailed = false;
                    _lastRunCompleted = true;
                    SetStatus(string.Format(
                        "Готово. Сохранено кадров: {0} за {1}",
                        result.Saved, FormatElapsed(result.Elapsed)));
                }

                UpdateStatusBrush();
            }
            catch (Exception ex)
            {
                SetStatus("Ошибка: " + ex.Message);
                Log("ИСКЛЮЧЕНИЕ: " + ex.Message);
            }
            finally
            {
                _isBusy = false;
                _isPaused = false;

                if (_pauseGate != null)
                {
                    _pauseGate.Dispose();
                    _pauseGate = null;
                }

                if (_cancellation != null)
                {
                    _cancellation.Dispose();
                    _cancellation = null;
                }

                UpdateStatusBrush();
            }
        }

        private void OnPauseClick(object sender, RoutedEventArgs e)
        {
            if (_pauseGate == null)
            {
                return;
            }

            if (_isPaused)
            {
                _pauseGate.Resume();
                _isPaused = false;
                SetStatus("Продолжаю обработку…");
                Log("Продолжение");
            }
            else
            {
                _pauseGate.Pause();
                _isPaused = true;
                SetStatus("Пауза");
                Log("Пауза");
            }

            UpdateStatusBrush();
        }

        private void OnStopClick(object sender, RoutedEventArgs e)
        {
            if (_cancellation == null)
            {
                return;
            }

            Log("Запрошена остановка…");

            if (_pauseGate != null && _isPaused)
            {
                // снимаем паузу, чтобы цикл заметил отмену
                _pauseGate.Resume();
                _isPaused = false;
            }

            try
            {
                _cancellation.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // уже отменён
            }

            UpdateStatusBrush();
        }

        // ================= Сводка и статус =================

        private void SetStatus(string text)
        {
            StatusTextBlock.Text = text;
        }

        private void UpdateStatusBrush()
        {
            if (_isPaused)
            {
                StatusTextBlock.Foreground = PausedBrush;
            }
            else if (_isBusy)
            {
                StatusTextBlock.Foreground = BusyBrush;
            }
            else
            {
                StatusTextBlock.Foreground = _lastRunFailed ? ErrorBrush : (_lastRunCompleted ? DoneBrush : IdleBrush);
            }
        }

        private void UpdateSummary()
        {
            // Во время загрузки XAML поля могут быть ещё не созданы —
            // в этом случае сводку обновим позже (при загрузке окна).
            if (StartTimeBox == null || EndTimeBox == null || SummaryTextBlock == null)
            {
                return;
            }

            var sb = new StringBuilder();
            sb.AppendLine("Видео: " + (string.IsNullOrEmpty(_videoPath) ? "Видео не выбрано" : _videoPath));
            sb.AppendLine("Папка: " + (string.IsNullOrEmpty(_outputDirectory) ? "Папка не выбрана" : _outputDirectory));

            if (_durationSeconds > 0)
            {
                sb.AppendLine("Длительность: " + SecondsToHms(_durationSeconds));
            }

            int startSecond;
            int endSecond;
            string error;

            if (TryParseHms(StartTimeBox.Text, out startSecond, out error))
            {
                sb.AppendLine("Начало: " + SecondsToHms(startSecond));
            }
            else
            {
                sb.AppendLine("Начало: ошибка ввода");
            }

            if (TryParseHms(EndTimeBox.Text, out endSecond, out error))
            {
                sb.AppendLine("Конец: " + SecondsToHms(endSecond));
            }
            else
            {
                sb.AppendLine("Конец: ошибка ввода");
            }

            if (startSecond <= endSecond && endSecond >= 0)
            {
                sb.AppendLine("Кадров к сохранению: " + (endSecond - startSecond + 1));
            }

            SummaryTextBlock.Text = sb.ToString().TrimEnd();
        }

        // ================= Командная строка =================

        /// <summary>
        /// Разбор аргументов командной строки:
        /// --video "путь" --output "папка" --start ЧЧ:ММ:СС --end ЧЧ:ММ:СС --autorun
        /// </summary>
        private void ApplyCommandLineArgs(string[] args)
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
                        var parts = new List<string> { value };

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
                            _videoPath = value;
                            VideoPathLabel.Text = _videoPath;
                        }

                        break;

                    case "--output":
                        if (value != null)
                        {
                            _outputDirectory = value;
                            FolderPathLabel.Text = _outputDirectory;
                        }

                        break;

                    case "--start":
                        if (value != null)
                        {
                            StartTimeBox.Text = value;
                        }

                        break;

                    case "--end":
                        if (value != null)
                        {
                            EndTimeBox.Text = value;
                        }

                        break;

                    case "--autorun":
                        autoRun = true;
                        break;
                }
            }

            if (!string.IsNullOrEmpty(_videoPath))
            {
                Log("Видео из командной строки: " + _videoPath);

                int duration = GetDuration(_videoPath, Log);
                _durationSeconds = duration;

                if (duration > 0)
                {
                    Log("Длительность видео: " + SecondsToHms(duration));
                }
            }

            if (!string.IsNullOrEmpty(_outputDirectory))
            {
                Log("Папка из командной строки: " + _outputDirectory);
            }

            UpdateSummary();

            if (autoRun)
            {
                OnStartClick(this, null);
            }
        }

        /// <summary>Принимает ли параметр путь к файлу/папке.</summary>
        private static bool IsPathOption(string key)
        {
            return key == "--video" || key == "--output";
        }

        /// <summary>Существует ли путь (файл или папка).</summary>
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
    }
}
