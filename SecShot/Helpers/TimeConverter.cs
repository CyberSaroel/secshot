using System;
using System.Globalization;

namespace SecShot.Helpers
{
    /// <summary>
    /// Преобразование времени ЧЧ:ММ:СС в секунды и обратно.
    /// Логика соответствует оригинальному Python-коду (extractor.py / main.py),
    /// но с явной проверкой корректности ввода.
    /// </summary>
    public static class TimeConverter
    {
        /// <summary>
        /// Разбирает строку вида ЧЧ:ММ:СС в количество секунд.
        /// Часы могут содержать больше двух цифр, минуты и секунды — только 00–59.
        /// </summary>
        public static bool TryParseHms(string text, out int seconds, out string error)
        {
            seconds = 0;
            error = null;

            if (string.IsNullOrWhiteSpace(text))
            {
                error = "Время должно быть в формате ЧЧ:ММ:СС";
                return false;
            }

            string[] parts = text.Trim().Split(':');
            if (parts.Length != 3)
            {
                error = "Время должно быть в формате ЧЧ:ММ:СС";
                return false;
            }

            int[] values = new int[3];
            for (int i = 0; i < 3; i++)
            {
                string part = parts[i].Trim();
                if (part.Length == 0 || !int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out values[i]) || values[i] < 0)
                {
                    error = "Время должно быть в формате ЧЧ:ММ:СС";
                    return false;
                }
            }

            int hours = values[0];
            int minutes = values[1];
            int secs = values[2];

            if (minutes > 59 || secs > 59)
            {
                error = "Минуты и секунды должны быть в диапазоне 00–59";
                return false;
            }

            try
            {
                seconds = checked(hours * 3600 + minutes * 60 + secs);
            }
            catch (OverflowException)
            {
                error = "Указан слишком большой промежуток времени";
                return false;
            }

            return true;
        }

        /// <summary>
        /// ЧЧ:ММ:СС для подписи на кадре (двоеточие допустимо).
        /// </summary>
        public static string SecondsToHms(int seconds)
        {
            if (seconds < 0)
            {
                seconds = 0;
            }

            int hours = seconds / 3600;
            int minutes = (seconds % 3600) / 60;
            int secs = seconds % 60;

            return string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}:{2:00}", hours, minutes, secs);
        }

        /// <summary>
        /// ЧЧ-ММ-СС для имени файла (двоеточие в Windows запрещено).
        /// </summary>
        public static string SecondsToFileName(int seconds)
        {
            if (seconds < 0)
            {
                seconds = 0;
            }

            int hours = seconds / 3600;
            int minutes = (seconds % 3600) / 60;
            int secs = seconds % 60;

            return string.Format(CultureInfo.InvariantCulture, "{0:00}-{1:00}-{2:00}", hours, minutes, secs);
        }

        /// <summary>
        /// Формат «мм:сс» либо «ч:мм:сс» — используется для прошедшего/оставшегося времени.
        /// </summary>
        public static string FormatElapsed(double seconds)
        {
            if (seconds < 0 || double.IsNaN(seconds) || double.IsInfinity(seconds))
            {
                seconds = 0;
            }

            long total = (long)Math.Floor(seconds);
            long hours = total / 3600;
            long minutes = (total % 3600) / 60;
            long secs = total % 60;

            return hours > 0
                ? string.Format(CultureInfo.InvariantCulture, "{0}:{1:00}:{2:00}", hours, minutes, secs)
                : string.Format(CultureInfo.InvariantCulture, "{0:00}:{1:00}", minutes, secs);
        }
    }
}
