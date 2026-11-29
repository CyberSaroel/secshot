using System;
using System.Threading;
using SecShot.Models;

namespace SecShot.Services
{
    /// <summary>
    /// Управление паузой и остановкой фоновой операции извлечения.
    /// </summary>
    public sealed class ExtractionControl : IDisposable
    {
        private readonly ManualResetEventSlim _resumeGate = new ManualResetEventSlim(true);

        public bool IsPaused { get; private set; }

        /// <summary>Поставить на паузу.</summary>
        public void Pause()
        {
            IsPaused = true;
            _resumeGate.Reset();
        }

        /// <summary>Продолжить с того же места.</summary>
        public void Resume()
        {
            IsPaused = false;
            _resumeGate.Set();
        }

        /// <summary>
        /// Ожидает снятия паузы. Возвращает false, если операцию надо прервать.
        /// </summary>
        public bool WaitWhilePaused(CancellationToken token)
        {
            while (!_resumeGate.Wait(100, token))
            {
                if (token.IsCancellationRequested)
                {
                    return false;
                }
            }

            return true;
        }

        public void Dispose()
        {
            _resumeGate.Dispose();
        }
    }
}
