using System;
using System.IO;
using System.Text;
using UnityEngine;


    public class ProceduralEventLogger : MonoBehaviour
    {
        [Header("References")]
        public walkDemonstrate runner;
            public Lolopupka.proceduralAnimation proc;  // drag your proceduralAnimation here
        public Transform body;             // usually the same GameObject as proc

        private const string LOG_DIR =
            @"C:\Users\sophi\Desktop\Uni\Semester7\ThesisLogs";
        private const string FILE_PREFIX = "events";

        [Header("Slope detector")]
        public float groundRayLength = 3f;
        public float rayStartHeight = 0.5f;
        public float slopeEventDegrees = 15f;

        [Header("Slip detector (per foot)")]
        public float plantedGroundDistance = 0.15f;  // foot considered planted if close to ground
        public float slipVelocityThreshold = 0.35f;   // how fast a planted foot can move before we call it slip
        public int slipCooldownFrames = 5;            // prevents spam

        private StreamWriter writer;
        private float startTime;
        private bool isLogging;

        private Transform[] legs;
        private Vector3[] lastLegPos;
        private int[] slipCooldown;

        private int slopeEventFrames;
        private int noGroundFrames;
        private int slipEvents;

        private void Start()
        {
            if (body == null) body = transform;
            BeginRun();
        }

        private void BeginRun()
        {
            if (runner == null)
            {
                Debug.LogError("[ProcEventLogger] runner not assigned.");
                return;
            }
            if (proc == null)
            {
                Debug.LogError("[ProcEventLogger] proc (proceduralAnimation) not assigned.");
                return;
            }

            legs = proc.GetLegArray();
            if (legs == null || legs.Length == 0)
            {
                Debug.LogError("[ProcEventLogger] No legs found in proceduralAnimation.");
                return;
            }

            lastLegPos = new Vector3[legs.Length];
            slipCooldown = new int[legs.Length];

            for (int i = 0; i < legs.Length; i++)
            {
                lastLegPos[i] = legs[i].position;
                slipCooldown[i] = 0;
            }

            Directory.CreateDirectory(LOG_DIR);

            string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            string path = Path.Combine(LOG_DIR, $"{FILE_PREFIX}_{timestamp}.csv");

            writer = new StreamWriter(path, false, Encoding.UTF8);
            writer.WriteLine("t,event,legIndex,value,runnerIndex");

            startTime = Time.time;
            isLogging = true;

            slopeEventFrames = 0;
            noGroundFrames = 0;
            slipEvents = 0;

            Debug.Log("[ProcEventLogger] Logging started: " + path);
        }

        private void EndRun()
        {
            if (!isLogging) return;
            isLogging = false;

            writer.WriteLine($"#SUMMARY,SLOPE_FRAMES,-1,{slopeEventFrames},-1");
            writer.WriteLine($"#SUMMARY,NO_GROUND_FRAMES,-1,{noGroundFrames},-1");
            writer.WriteLine($"#SUMMARY,SLIP_EVENTS,-1,{slipEvents},-1");

            writer.Flush();
            writer.Close();
            writer = null;

            Debug.Log("[ProcEventLogger] Logging ended.");
        }

        private void FixedUpdate()
        {
            if (!isLogging) return;

            float t = Time.time - startTime;
            int idx = runner != null ? runner.CurrentIndex : -1;

            // --- SLOPE under body (uses proc layerMask so it matches your ground) ---
            LayerMask groundMask = proc.GetLayerMask();
            Vector3 rayOrigin = body.position + Vector3.up * rayStartHeight;

            if (Physics.Raycast(rayOrigin, Vector3.down, out RaycastHit hit, groundRayLength, groundMask))
            {
                float slope = Vector3.Angle(hit.normal, Vector3.up);
                if (slope > slopeEventDegrees)
                {
                    slopeEventFrames++;
                    writer.WriteLine($"{t:F4},SLOPE,-1,{slope:F2},{idx}");
                }
            }
            else
            {
                noGroundFrames++;
                writer.WriteLine($"{t:F4},NO_GROUND,-1,0,{idx}");
            }

            // --- SLIP per foot ---
            for (int i = 0; i < legs.Length; i++)
            {
                if (slipCooldown[i] > 0) slipCooldown[i]--;

                // Your code already knows whether the leg is moving:
                bool moving = proc.IsLegMoving(i);

                // Consider it "planted" if close to ground and not moving
                float distToGround = proc.GetDistanceToGround(i);
                bool planted = (!moving) && (distToGround > 0f) && (distToGround <= plantedGroundDistance);

                Vector3 legPos = legs[i].position;
                float legVel = (legPos - lastLegPos[i]).magnitude / Time.fixedDeltaTime;
                lastLegPos[i] = legPos;

                if (planted && legVel > slipVelocityThreshold && slipCooldown[i] == 0)
                {
                    slipEvents++;
                    writer.WriteLine($"{t:F4},SLIP,{i},{legVel:F3},{idx}");
                    slipCooldown[i] = slipCooldownFrames;
                }
            }

            if (runner != null && runner.IsFinished)
                EndRun();
        }

        private void OnDestroy()
        {
            if (writer != null) EndRun();
        }
    }
