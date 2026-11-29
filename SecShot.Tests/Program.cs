using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using SecShot.Helpers;
using SecShot.Models;
using SecShot.Services;

namespace SecShot.Tests
{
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

            Check(TimeConverter.TryParseHms("00:00:05", out seconds, out error) && seconds == 5, "разбор 00:00:05 -> 5");
            Check(TimeConverter.TryParseHms("01:02:03", out seconds, out error) && seconds == 3723, "разбор 01:02:03 -> 3723");
            Check(!TimeConverter.TryParseHms("aa:bb:cc", out seconds, out error), "некорректный ввод отклонён");
            Check(!TimeConverter.TryParseHms("00:99:00", out seconds, out error), "минуты > 59 отклонены");
            Check(!TimeConverter.TryParseHms("00:00", out seconds, out error), "неполный формат отклонён");
            Check(TimeConverter.SecondsToFileName(3723) == "01-02-03", "имя файла 01-02-03");
            Check(TimeConverter.SecondsToHms(3723) == "01:02:03", "метка 01:02:03");

            if (args.Length < 2)
            {
                Console.WriteLine("Нет путей для теста.");
                return _failures == 0 ? 0 : 1;
            }

            string video = args[0];
            string output = args[1];

            // ---------- 2. Длительность видео ----------
            int duration = VideoService.GetDuration(video, m => Console.WriteLine("  [log] " + m));
            Check(duration > 0, "длительность видео определена: " + duration + " c");

            // ---------- 3. Извлечение кадров ----------
            Directory.CreateDirectory(output);

            var settings = new ExtractionSettings
            {
                VideoPath = video,
                OutputDirectory = output,
                StartSecond = 0,
                EndSecond = 4,
                FromStart = true,
                ToEnd = false
            };

            var progress = new Progress<ExtractionProgress>(p =>
            {
                // прогресс приходит в UI-поток консольного теста
            });

            var extractor = new FrameExtractor(m => Console.WriteLine("  [log] " + m), progress);
            using (var control = new ExtractionControl())
            using (var cts = new CancellationTokenSource())
            {
                ExtractionResult result = extractor.Extract(settings, control, cts.Token);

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
            var settings2 = new ExtractionSettings
            {
                VideoPath = video,
                OutputDirectory = output,
                StartSecond = 0,
                EndSecond = 40,
                FromStart = true,
                ToEnd = false
            };

            using (var control = new ExtractionControl())
            using (var cts = new CancellationTokenSource())
            {
                var extractor2 = new FrameExtractor(m => { }, null);

                // ставим на паузу ДО старта — цикл должен зависнуть на первом же кадре
                control.Pause();

                Task<ExtractionResult> task = Task.Run(() => extractor2.Extract(settings2, control, cts.Token));

                Thread.Sleep(800);
                Check(!task.IsCompleted, "пауза действительно останавливает обработку");

                control.Resume();
                Thread.Sleep(200);
                cts.Cancel();

                ExtractionResult stopResult = task.GetAwaiter().GetResult();
                Check(stopResult.Stopped, "остановка пользователем сработала");
            }

            Console.WriteLine(_failures == 0 ? "=== ВСЕ ТЕСТЫ ПРОЙДЕНЫ ===" : "=== ОШИБОК: " + _failures + " ===");
            return _failures == 0 ? 0 : 1;
        }
    }
}
