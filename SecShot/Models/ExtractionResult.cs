namespace SecShot.Models
{
    /// <summary>
    /// Итог обработки.
    /// </summary>
    public sealed class ExtractionResult
    {
        /// <summary>Сколько кадров сохранено.</summary>
        public int Saved { get; set; }

        /// <summary>Сколько кадров не удалось прочитать (ошибки декодирования).</summary>
        public int ReadFailed { get; set; }

        /// <summary>Сколько кадров не удалось записать (ошибки записи).</summary>
        public int WriteFailed { get; set; }

        /// <summary>Общее время обработки (секунды).</summary>
        public double Elapsed { get; set; }

        /// <summary>Была ли обработка остановлена пользователем.</summary>
        public bool Stopped { get; set; }

        /// <summary>Текст ошибки (если обработка завершилась исключением).</summary>
        public string Error { get; set; }

        /// <summary>Произошла ли ошибка.</summary>
        public bool Failed
        {
            get { return !string.IsNullOrEmpty(Error); }
        }
    }
}
