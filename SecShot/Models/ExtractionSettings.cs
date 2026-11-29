namespace SecShot.Models
{
    /// <summary>
    /// Параметры извлечения кадров, сформированные из состояния интерфейса.
    /// </summary>
    public sealed class ExtractionSettings
    {
        /// <summary>Путь к видеофайлу.</summary>
        public string VideoPath { get; set; }

        /// <summary>Папка сохранения кадров.</summary>
        public string OutputDirectory { get; set; }

        /// <summary>Начальная секунда (включительно).</summary>
        public int StartSecond { get; set; }

        /// <summary>Конечная секунда (включительно).</summary>
        public int EndSecond { get; set; }

        /// <summary>Начинать с нулевой секунды видео.</summary>
        public bool FromStart { get; set; }

        /// <summary>Заканчивать на последней секунде видео.</summary>
        public bool ToEnd { get; set; }

        /// <summary>Длительность видео в секундах (0 — неизвестно).</summary>
        public int DurationSeconds { get; set; }
    }
}
