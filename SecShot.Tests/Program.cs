using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using OpenCvSharp;
using SecShot;

namespace SecShot.Tests
{
    /// <summary>
    /// Функциональные тесты SecShot: разбор времени, извлечение кадров,
    /// работа с кириллическими путями, пауза и остановка.
    /// Тестовое видео генерируется средствами OpenCV — внешний FFmpeg не нужен.
    /// </summary>
    internal static class Program
    {
        private static int _failures;

        private static void Check(bool condition, string message)
        {
            Console.WriteLine((condition ? "OK   " : "FAIL ") + message);
            if (!condition)
            {
                _failures++;
            }
        }

        private static int Main(string[] args)
        {
            // ---------- 1. Разбор времени ----------
            int seconds;
            string error;

            Check(MainWindow.TryParseHms("00:00:05", out seconds, out error) && seconds == 5, "разбор 00:00:05 -> 5");
            Check(MainWindow.TryParseHms("01:02:03", out seconds, out error) && seconds == 3723, "разбор 01:02:03 -> 3723");
            Check(!MainWindow.TryParseHms("aa:bb:cc", out seconds, out error), "некорректный ввод отклонён");
            Check(!MainWindow.TryParseHms("00:99:00", out seconds, out error), "минуты > 59 отклонены");
            Check(!MainWindow.TryParseHms("00:00", out seconds, out error), "неполный формат отклонён");
            Check(MainWindow.SecondsToFileName(3723) == "01-02-03", "имя файла 01-02-03");
            Check(MainWindow.SecondsToHms(3723) == "01:02:03", "метка 01:02:03");

            // ---------- Подготовка: тестовое видео ----------
            string workDir = args.Length > 0
                ? args[0]
                : Path.Combine(Path.GetTempPath(), "secshot-tests-" + Guid.NewGuid().ToString("N"));

            Directory.CreateDirectory(workDir);

            string video = Path.Combine(workDir, "test-video.avi");
            string output = Path.Combine(workDir, "frames");

            Check(CreateTestVideo(video, 8), "тестовое видео создано: " + video);

            if (!File.Exists(video))
            {
                Console.WriteLine("=== ОШИБОК: не удалось создать тестовое видео ===");
                return 1;
            }

            // ---------- 2. Длительность видео ----------
            int duration = MainWindow.GetDuration(video, m => Console.WriteLine("  [log] " + m));
            Check(duration >= 7, "длительность видео определена: " + duration + " c");

            // ---------- 3. Извлечение кадров ----------
            Directory.CreateDirectory(output);

            using (var gate = new MainWindow.PauseGate())
            using (var cts = new CancellationTokenSource())
            {
                MainWindow.FrameExtractionResult result = MainWindow.ExtractFrames(
                    video, output, 0, 4, true, false,
                    m => Console.WriteLine("  [log] " + m),
                    null, gate, cts.Token);

                Check(!result.Failed, "извлечение без ошибок: " + result.Error);
                Check(result.Saved == 5, "сохранено 5 кадров (секунды 0..4), получено " + result.Saved);
                Check(result.ReadFailed == 0, "все кадры прочитаны, ошибок чтения: " + result.ReadFailed);
                Check(result.WriteFailed == 0, "все файлы записаны, ошибок записи: " + result.WriteFailed);
            }

            // ---------- 4. Имена файлов ----------
            string[] expected = { "00-00-00.jpg", "00-00-01.jpg", "00-00-02.jpg", "00-00-03.jpg", "00-00-04.jpg" };
            foreach (string name in expected)
            {
                string path = Path.Combine(output, name);
                Check(File.Exists(path) && new FileInfo(path).Length > 0, "файл создан: " + name);
            }

            // ---------- 5. Пауза и остановка ----------
            using (var gate = new MainWindow.PauseGate())
            using (var cts = new CancellationTokenSource())
            {
                // ставим на паузу ДО старта — цикл должен зависнуть на первом же кадре
                gate.Pause();

                Task<MainWindow.FrameExtractionResult> task = Task.Run(() => MainWindow.ExtractFrames(
                    video, output, 0, 40, true, false,
                    m => { },
                    null, gate, cts.Token));

                Thread.Sleep(800);
                Check(!task.IsCompleted, "пауза действительно останавливает обработку");

                // отмена во время паузы: цикл должен выйти с признаком «остановлено»
                cts.Cancel();

                MainWindow.FrameExtractionResult stopResult = task.GetAwaiter().GetResult();
                Check(stopResult.Stopped, "остановка пользователем сработала");
            }

            // ---------- 6. Кириллический путь ----------
            string cyrillicDir = Path.Combine(workDir, "Кириллица");
            Directory.CreateDirectory(cyrillicDir);

            string cyrillicVideo = Path.Combine(cyrillicDir, "русское видео.avi");
            File.Copy(video, cyrillicVideo, true);

            string cyrillicOutput = Path.Combine(cyrillicDir, "кадры");
            Directory.CreateDirectory(cyrillicOutput);

            using (var gate = new MainWindow.PauseGate())
            using (var cts = new CancellationTokenSource())
            {
                MainWindow.FrameExtractionResult cyrillicResult = MainWindow.ExtractFrames(
                    cyrillicVideo, cyrillicOutput, 0, 2, true, false,
                    m => Console.WriteLine("  [log] " + m),
                    null, gate, cts.Token);

                Check(!cyrillicResult.Failed, "извлечение с кириллицей без ошибок: " + cyrillicResult.Error);
                Check(cyrillicResult.Saved == 3, "сохранено 3 кадра в кириллической папке, получено " + cyrillicResult.Saved);
            }

            // ---------- 7. Чистка ----------
            if (args.Length == 0)
            {
                try
                {
                    Directory.Delete(workDir, true);
                }
                catch (Exception ex)
                {
                    Console.WriteLine("  [log] не удалось удалить временную папку: " + ex.Message);
                }
            }
            else
            {
                Console.WriteLine("Рабочая папка сохранена: " + workDir);
            }

            Console.WriteLine(_failures == 0 ? "=== ВСЕ ТЕСТЫ ПРОЙДЕНЫ ===" : "=== ОШИБОК: " + _failures + " ===");
            return _failures == 0 ? 0 : 1;
        }

        /// <summary>
        /// Создаёт короткое тестовое видео средствами OpenCV (без внешнего FFmpeg).
        /// </summary>
        private static bool CreateTestVideo(string path, int seconds)
        {
            const int width = 320;
            const int height = 240;
            const double fps = 10;

            try
            {
                using (var writer = new VideoWriter(path, FourCC.MJPG, fps, new OpenCvSharp.Size(width, height)))
                {
                    if (!writer.IsOpened())
                    {
                        return false;
                    }

                    using (var frame = new Mat(height, width, MatType.CV_8UC3, Scalar.All(40)))
                    {
                        for (int i = 0; i < seconds * (int)fps; i++)
                        {
                            Cv2.Rectangle(frame,
                                new OpenCvSharp.Rect(10, 10 + (i % 60), 60, 40),
                                Scalar.All(0),
                                -1);

                            Cv2.PutText(frame, i.ToString(),
                                new OpenCvSharp.Point(120, 120),
                                HersheyFonts.HersheySimplex,
                                1.0,
                                Scalar.All(255),
                                2);

                            writer.Write(frame);
                        }
                    }
                }

                return File.Exists(path) && new FileInfo(path).Length > 0;
            }
            catch (Exception ex)
            {
                Console.WriteLine("  [log] ошибка создания тестового видео: " + ex.Message);
                return false;
            }
        }
    }
}
