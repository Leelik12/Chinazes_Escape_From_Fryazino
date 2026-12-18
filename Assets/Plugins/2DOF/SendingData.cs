using System;
using System.IO.MemoryMappedFiles;
using System.Threading;

namespace _2DOF
{
    // Передаёт телеметрию в общую память для ПО платформы.
    public sealed class SendingData
    {
        public const int WAIT_TIME = 20;
        private const string MAP_NAME = "2DOFMemoryDataGrabber";
        private const int VALUES_COUNT = 6;

        private readonly object gate = new object();
        private ObjectTelemetryData latest;
        private Thread thread;
        private bool running;
        private bool restartRequested;

        public void Publish(ObjectTelemetryData sample)
        {
            lock (gate) latest = sample;
        }

        public void SendingStart()
        {
            lock (gate)
            {
                if (running) return;
                if (thread != null)
                {
                    // Если предыдущая остановка ещё завершается, сначала даём ей записать нейтраль.
                    restartRequested = true;
                    return;
                }
                StartWorker();
            }
        }

        public bool SendingStop()
        {
            Thread worker;
            lock (gate)
            {
                running = false;
                restartRequested = false;
                latest = default;
                worker = thread;
                Monitor.Pulse(gate);
            }

            return worker == null || worker.Join(WAIT_TIME * 5);
        }

        // Вызывается под gate. Предыдущий поток уже закрыл отображение.
        private void StartWorker()
        {
            running = true;
            thread = new Thread(HandlerData) { IsBackground = true, Name = "2DOF telemetry" };
            thread.Start();
        }

        private void HandlerData()
        {
            try
            {
                using var memoryMappedFile = MemoryMappedFile.CreateOrOpen(MAP_NAME, VALUES_COUNT * sizeof(double));
                using var accessor = memoryMappedFile.CreateViewAccessor();
                var values = new double[VALUES_COUNT];

                lock (gate)
                {
                    try
                    {
                        while (running)
                        {
                            latest.CopyTo(values);
                            accessor.WriteArray(0, values, 0, VALUES_COUNT);
                            Monitor.Wait(gate, WAIT_TIME);
                        }
                    }
                    finally
                    {
                        // Нейтраль записывается последней, до запуска нового потока.
                        Array.Clear(values, 0, values.Length);
                        accessor.WriteArray(0, values, 0, VALUES_COUNT);
                    }
                }
            }
            catch (Exception exception)
            {
                UnityEngine.Debug.LogWarning("2DOF: связь с общей памятью не подтверждена: " + exception.Message);
            }
            finally
            {
                lock (gate)
                {
                    running = false;
                    thread = null;
                    if (restartRequested)
                    {
                        restartRequested = false;
                        StartWorker();
                    }
                }
            }
        }
    }
}
