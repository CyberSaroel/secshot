namespace SecShot.Models
{
    /// <summary>
    /// Промежуточный прогресс извлечения кадров.
    /// </summary>
    public sealed class ExtractionProgress
    {
        /// <summary>Сколько секунд уже обработано.</summary>
        public int Done { get; set; }

        /// <summary>Всего секунд в диапазоне.</summary>
        public int Total { get; set; }

        /// <summary>Затраченное время (секунды).</summary>
        public double Elapsed { get; set; }

        /// <summary>Примерное оставшееся время (секунды).</summary>
        public double Eta { get; set; }

        /// <summary>Номер текущей секунды (для журнала).</summary>
        public int CurrentSecond { get; set; }
    }
}
