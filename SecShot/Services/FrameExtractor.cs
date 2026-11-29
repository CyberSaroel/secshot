using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using OpenCvSharp;
using SecShot.Helpers;
using SecShot.Models;

namespace SecShot.Services
{
    /// <summary>
    /// Извлечение кадров из видео — по одному кадру на каждую целую секунду.
    /// Алгоритм соответствует оригинальному extractor.py.
    /// </summary>
    public sealed class FrameExtractor
    {
        private readonly Action<string> _log;
        private readonly IProgress<ExtractionProgress> _progress;

        public FrameExtractor(Action<string> log, IProgress<ExtractionProgress> progress)
        {
            _log = log ?? (message => { });
            _progress = progress;
        }

        /// <summary>
        /// Основной цикл извлечения. Выполняется в фоновом потоке.
        /// </summary>
        public ExtractionResult Extract(ExtractionSettings settings, ExtractionControl control, CancellationToken token)
        {
            var result = new ExtractionResult();
            var stopwatch = Stopwatch.StartNew();
            VideoOpenResult opened = null;

            try
            {
                _log("OpenCV версия: " + GetOpenCvVersion());
                _log("=== Старт ===");
                _log("Видео: " + settings.VideoPath);
                _log("Папка: " + settings.OutputDirectory);

                opened = VideoService.Open(settings.VideoPath, _log);

                VideoCapture capture = opened.Capture;

                string backend = VideoService.GetBackendName(capture);
                double fps = capture.Get(VideoCaptureProperties.Fps);
                double totalFrames = capture.Get(VideoCaptureProperties.FrameCount);
                int width = (int)capture.Get(VideoCaptureProperties.FrameWidth);
                int height = (int)capture.Get(VideoCaptureProperties.FrameHeight);
                _log("Бэкенд: " + backend + ", fps=" + fps + ", кадров=" + totalFrames + ", размер=" + width + "x" + height);

                if (fps <= 0 || double.IsNaN(fps) || double.IsInfinity(fps))
                {
                    fps = 25;
                    _log("fps не определён — беру 25 по умолчанию");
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

                    _log("Кол-во кадров неизвестно — длительность по времени: " + duration.ToString("0.0") + " c");
                }

                int lastSecond = duration > 0 ? (int)duration : 0;

                int startSecond = settings.StartSecond;
                int endSecond = settings.EndSecond;

                if (settings.FromStart)
                {
                    startSecond = 0;
                }

                if (settings.ToEnd && lastSecond > 0)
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

                _log("Диапазон: " + startSecond + ".." + endSecond + " c (последняя секунда ~" + lastSecond + ")");

                FileService.EnsureWritableDirectory(settings.OutputDirectory);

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
                            _log("Остановлено пользователем");
                            break;
                        }

                        // ПАУЗА
                        if (control != null && !control.WaitWhilePaused(token))
                        {
                            stopped = true;
                            _log("Остановлено пользователем");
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
                            _log("[" + TimeConverter.SecondsToHms(second) + "] ошибка чтения кадра: " + ex.Message);
                            readOk = false;
                        }

                        if (!readOk || frame.Empty())
                        {
                            readFail++;
                            _log("[" + TimeConverter.SecondsToHms(second) + "] кадр не прочитан (декодер не отдал картинку)");
                        }
                        else
                        {
                            TimestampService.DrawTimestamp(frame, second);

                            string filename = Path.Combine(
                                settings.OutputDirectory,
                                TimeConverter.SecondsToFileName(second) + ".jpg");

                            if (FileService.SaveJpegUnicode(filename, frame))
                            {
                                saved++;
                            }
                            else
                            {
                                writeFail++;
                                _log("[" + TimeConverter.SecondsToHms(second) + "] не удалось записать файл: " + filename);
                            }
                        }

                        ReportProgress(i + 1, total, second, stopwatch);
                    }
                }

                result.Saved = saved;
                result.ReadFailed = readFail;
                result.WriteFailed = writeFail;
                result.Stopped = stopped;

                string statusNote = stopped ? " (остановлено)" : string.Empty;
                _log("ИТОГ: сохранено=" + saved + ", не прочитано=" + readFail + ", не записано=" + writeFail + statusNote);

                if (saved == 0 && readFail > 0 && writeFail == 0)
                {
                    _log("Диагноз: видео не декодируется на этом ПК (нет FFmpeg/кодеков в сборке).");
                }
                else if (saved == 0 && writeFail > 0)
                {
                    _log("Диагноз: не получается записать файлы (путь/права/кириллица).");
                }

                if (saved == 0 && !stopped)
                {
                    _log("ВНИМАНИЕ: не сохранено ни одного кадра — смотри журнал выше.");
                }

                return result;
            }
            catch (OperationCanceledException)
            {
                result.Stopped = true;
                result.Elapsed = stopwatch.Elapsed.TotalSeconds;
                _log("Остановлено пользователем");
                return result;
            }
            catch (Exception ex)
            {
                result.Error = ex.Message;
                result.Stopped = true;
                result.Elapsed = stopwatch.Elapsed.TotalSeconds;
                _log("ОШИБКА: " + ex.Message);
                return result;
            }
            finally
            {
                if (opened != null)
                {
                    opened.Dispose();
                    opened = null;
                }

                result.Elapsed = stopwatch.Elapsed.TotalSeconds;
            }
        }

        private void ReportProgress(int done, int total, int second, Stopwatch stopwatch)
        {
            if (_progress == null)
            {
                return;
            }

            double elapsed = stopwatch.Elapsed.TotalSeconds;
            double eta = done > 0 ? (elapsed / done * (total - done)) : 0;

            _progress.Report(new ExtractionProgress
            {
                Done = done,
                Total = total,
                Elapsed = elapsed,
                Eta = eta,
                CurrentSecond = second
            });
        }

        /// <summary>
        /// Версия OpenCV для журнала.
        /// </summary>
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
    }
}
