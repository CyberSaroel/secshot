using System;
using System.IO;
using OpenCvSharp;

namespace SecShot.Services
{
    /// <summary>
    /// Работа с видеофайлом: определение длительности и открытие capture
    /// с учётом кириллических путей.
    /// </summary>
    public static class VideoService
    {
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
        /// Создаёт временную копию видео с ASCII-путём.
        /// </summary>
        public static string CreateAsciiTemporaryCopy(string sourcePath, Action<string> log)
        {
            string extension = Path.GetExtension(sourcePath);
            if (string.IsNullOrEmpty(extension))
            {
                extension = ".mp4";
            }

            string tempPath = Path.Combine(Path.GetTempPath(), "secshot_" + Guid.NewGuid().ToString("N") + extension);
            File.Copy(sourcePath, tempPath, true);
            if (log != null)
            {
                log("Временная ASCII-копия видео: " + tempPath);
            }

            return tempPath;
        }

        /// <summary>
        /// Открывает видео. Если видеобэкенд не смог открыть путь с кириллицей —
        /// использует временную копию с ASCII-путём.
        /// </summary>
        public static VideoOpenResult Open(string videoPath, Action<string> log)
        {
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

            string tempCopy = null;

            if (!opened && !PathIsAscii(videoPath))
            {
                if (log != null)
                {
                    log("Путь к видео содержит русские буквы — копирую во временный файл с латинским путём");
                }

                try
                {
                    tempCopy = CreateAsciiTemporaryCopy(videoPath, log);
                    capture = new VideoCapture();
                    opened = capture.Open(tempCopy);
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
                VideoOpenResult.DeleteTemporaryCopy(tempCopy);
                capture.Dispose();
                throw new InvalidOperationException(
                    "Не удалось открыть видео. Возможно, на этом ПК нет кодеков/FFmpeg " +
                    "для OpenCV, либо путь к файлу недоступен.");
            }

            return new VideoOpenResult(capture, tempCopy);
        }

        /// <summary>
        /// Имя видеобэкенда (для журнала).
        /// </summary>
        public static string GetBackendName(VideoCapture capture)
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
            VideoOpenResult opened = null;

            try
            {
                opened = Open(videoPath, null);

                double fps = opened.Capture.Get(VideoCaptureProperties.Fps);
                double totalFrames = opened.Capture.Get(VideoCaptureProperties.FrameCount);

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
                        opened.Capture.Set(VideoCaptureProperties.PosAviRatio, 1.0);
                        duration = opened.Capture.Get(VideoCaptureProperties.PosMsec) / 1000.0;
                        opened.Capture.Set(VideoCaptureProperties.PosMsec, 0);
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
                if (opened != null)
                {
                    opened.Dispose();
                }
            }
        }
    }
}
