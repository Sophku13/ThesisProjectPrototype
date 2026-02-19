using System;
using System.IO;
using System.Text;
using UnityEngine;

    public class TelemetryLogger : MonoBehaviour
    {
        [Header("References")]
        public walkDemonstrate runner;
        public Transform body; // usually root transform; assign if needed

        [Header("Logging")]
        public bool logInFixedUpdate = true;
        public string filePrefix = "run";
        public bool autoStart = true;

        private StreamWriter writer;
        private string filePath;

        private Vector3 lastPos;
        private float startTime;
        private bool isLogging;

        private void Start()
        {
            if (body == null) body = transform;
            if (autoStart) BeginRun();
        }

        private void FixedUpdate()
        {
            if (!logInFixedUpdate) return;
            if (!isLogging) return;
            LogFrame(Time.fixedDeltaTime);
        }

        private void Update()
        {
            if (logInFixedUpdate) return;
            if (!isLogging) return;
            LogFrame(Time.deltaTime);
        }

        public void BeginRun()
        {
            if (runner == null)
            {
                Debug.LogError("TelemetryLogger: runner not assigned.");
                return;
            }

            // create file
            var dir = @"C:\Users\sophi\Desktop\Uni\Semester7\ThesisLogs";
                Directory.CreateDirectory(dir);


            var timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            filePath = Path.Combine(dir, $"{filePrefix}_{timestamp}.csv");
            writer = new StreamWriter(filePath, false, Encoding.UTF8);

            // header
            writer.WriteLine("t,px,py,pz,qx,qy,qz,qw,vel,runnerIndex,finished");

            startTime = Time.time;
            lastPos = body.position;
            isLogging = true;

            Debug.Log($"Logging started: {filePath}");
        }

        public void EndRun()
        {
            if (!isLogging) return;
            isLogging = false;

            writer?.Flush();
            writer?.Close();
            writer = null;

            Debug.Log($"Logging ended: {filePath}");
        }

        private void LogFrame(float dt)
        {
            var t = Time.time - startTime;

            var pos = body.position;
            var rot = body.rotation;

            // simple velocity magnitude
            float vel = (pos - lastPos).magnitude / Mathf.Max(dt, 0.0001f);
            lastPos = pos;

            int idx = runner != null ? runner.CurrentIndex : -1;
            bool finished = runner != null && runner.IsFinished;

            writer.WriteLine(
                $"{t:F4},{pos.x:F4},{pos.y:F4},{pos.z:F4}," +
                $"{rot.x:F4},{rot.y:F4},{rot.z:F4},{rot.w:F4}," +
                $"{vel:F4},{idx},{(finished ? 1 : 0)}"
            );

            // auto stop if scenario finished
            if (finished)
            {
                EndRun();
            }
        }

        private void OnDestroy()
        {
            // safety close
            if (writer != null) EndRun();
        }
    }
