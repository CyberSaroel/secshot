using System;
using System.IO;
using OpenCvSharp;

namespace SecShot.Services
{
    /// <summary>
    /// Открытый видеофайл: сам capture и, при необходимости, временная ASCII-копия.
    /// </summary>
    public sealed class VideoOpenResult : IDisposable
    {
        public VideoCapture Capture { get; private set; }
        public string TemporaryCopyPath { get; private set; }

        public VideoOpenResult(VideoCapture capture, string temporaryCopyPath)
        {
            Capture = capture;
            TemporaryCopyPath = temporaryCopyPath;
        }

        public void Dispose()
        {
            if (Capture != null)
            {
                try
                {
                    Capture.Release();
                }
                catch (Exception)
                {
                    // освобождение ресурсов не должно бросать исключений
                }

                Capture.Dispose();
                Capture = null;
            }

            DeleteTemporaryCopy(TemporaryCopyPath);
            TemporaryCopyPath = null;
        }

        /// <summary>
        /// Удаляет временную копию видео. Вызывается в finally — утечек быть не должно.
        /// </summary>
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
    }
}
