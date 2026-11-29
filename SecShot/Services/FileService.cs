using System;
using System.IO;
using System.Text;
using OpenCvSharp;

namespace SecShot.Services
{
    /// <summary>
    /// Работа с файловой системой: проверка прав на запись, сохранение кадров
    /// в формате JPG (с поддержкой кириллических путей), запись журнала в файл.
    /// </summary>
    public static class FileService
    {
        /// <summary>
        /// Создаёт папку (если нужно) и проверяет, что в неё реально можно писать.
        /// Бросает IOException с понятным текстом при неудаче.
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
        /// Сохраняет кадр в JPG.
        /// cv2.imwrite в Python не умеет писать по путям с кириллицей на Windows
        /// и молча возвращает False, поэтому кодируем кадр в память и пишем файл сами.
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

        /// <summary>
        /// Открывает папку в Проводнике Windows.
        /// </summary>
        public static void OpenFolderInExplorer(string directory)
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                throw new IOException("Папка не выбрана");
            }

            System.Diagnostics.Process.Start("explorer.exe", "\"" + directory + "\"");
        }

        /// <summary>
        /// Дописывает строку в журнал на диске (UTF-8), как это делал app.log в Python-версии.
        /// </summary>
        public static void AppendLog(string logFilePath, string message)
        {
            try
            {
                File.AppendAllText(logFilePath, message + Environment.NewLine, new UTF8Encoding(false));
            }
            catch (Exception)
            {
                // Недоступность файла журнала не должна ломать обработку.
            }
        }
    }
}
