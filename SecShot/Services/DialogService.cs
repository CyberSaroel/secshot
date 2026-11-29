using System;
using System.IO;
using System.Windows.Forms;

namespace SecShot.Services
{
    /// <summary>
    /// Диалоги выбора видеофайла и папки.
    /// </summary>
    public static class DialogService
    {
        /// <summary>
        /// Открывает диалог выбора видео. Возвращает путь или null.
        /// </summary>
        public static string PickVideoFile(string initialDirectory)
        {
            using (var dialog = new OpenFileDialog())
            {
                dialog.Title = "Выберите видеофайл";
                dialog.Filter =
                    "Видео (*.mp4;*.avi;*.mkv;*.mov;*.wmv;*.flv;*.webm;*.m4v;*.mpeg;*.mpg;*.3gp;*.ts)|" +
                    "*.mp4;*.avi;*.mkv;*.mov;*.wmv;*.flv;*.webm;*.m4v;*.mpeg;*.mpg;*.3gp;*.ts|" +
                    "Все файлы (*.*)|*.*";

                if (!string.IsNullOrWhiteSpace(initialDirectory) && Directory.Exists(initialDirectory))
                {
                    dialog.InitialDirectory = initialDirectory;
                }

                if (dialog.ShowDialog() == DialogResult.OK)
                {
                    return dialog.FileName;
                }

                return null;
            }
        }

        /// <summary>
        /// Открывает диалог выбора папки. Возвращает путь или null.
        /// </summary>
        public static string PickFolder(string initialDirectory)
        {
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = "Выберите папку для сохранения кадров";
                dialog.ShowNewFolderButton = true;

                if (!string.IsNullOrWhiteSpace(initialDirectory) && Directory.Exists(initialDirectory))
                {
                    dialog.SelectedPath = initialDirectory;
                }

                if (dialog.ShowDialog() == DialogResult.OK)
                {
                    return dialog.SelectedPath;
                }

                return null;
            }
        }
    }
}
