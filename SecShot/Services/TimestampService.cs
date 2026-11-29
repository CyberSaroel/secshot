using OpenCvSharp;

namespace SecShot.Services
{
    /// <summary>
    /// Нанесение временной метки на кадр (левый нижний угол).
    /// Поведение полностью соответствует оригинальному extractor.py.
    /// </summary>
    public static class TimestampService
    {
        private const double FontScale = 0.9;
        private const int TextThickness = 2;
        private const int OutlineThickness = TextThickness + 3; // 5 — как thickness + 3 в Python
        private const int TextX = 12;
        private const int TextOffsetFromBottom = 15;

        /// <summary>
        /// Рисует подпись вида ЧЧ:ММ:СС-ЧЧ:ММ:СС в левом нижнем углу кадра:
        /// чёрная обводка + белый текст, чтобы читалось на любом фоне.
        /// </summary>
        public static void DrawTimestamp(Mat frame, int second)
        {
            if (frame == null || frame.Empty())
            {
                return;
            }

            string text = Helpers.TimeConverter.SecondsToHms(second) + "-" + Helpers.TimeConverter.SecondsToHms(second + 1);
            int height = frame.Height;
            var origin = new Point(TextX, height - TextOffsetFromBottom);

            Cv2.PutText(frame, text, origin, HersheyFonts.HersheySimplex, FontScale,
                Scalar.Black, OutlineThickness, LineTypes.AntiAlias);

            Cv2.PutText(frame, text, origin, HersheyFonts.HersheySimplex, FontScale,
                Scalar.White, TextThickness, LineTypes.AntiAlias);
        }
    }
}
