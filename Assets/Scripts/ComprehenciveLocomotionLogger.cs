using System;
using System.IO;
using System.Text;
using System.Collections.Generic;
using UnityEngine;

public class ComprehensiveLocomotionLogger : MonoBehaviour
{
    [Header("References")]
    public walkDemonstrate runner;
    public Lolopupka.proceduralAnimation proc;
    public Transform body;

    [Header("Joint Tracking")]
        public Transform[] trackedJoints;

    [Header("Logging Settings")]
    public bool logInFixedUpdate = true;
    private const string LOG_DIR = @"C:\Users\sophi\Desktop\Uni\Semester7\ThesisLogs";
    private const string FILE_PREFIX = "comprehensive";

    [Header("Terrain Analysis")]
    public float groundRayLength = 3f;
    public float rayStartHeight = 0.5f;
    public float slopeThreshold = 15f;

    [Header("Slip Detection")]
    public float plantedGroundDistance = 0.15f;
    public float slipVelocityThreshold = 0.35f;
    public int slipCooldownFrames = 5;

    // Writers
    private StreamWriter frameWriter;
    private StreamWriter eventWriter;
    private StreamWriter cycleWriter;

    // State tracking
    private float startTime;
    private bool isLogging;
    private int frameCount;

    // Per-leg tracking
    private Transform[] legs;
    private Vector3[] lastLegPos;
    private bool[] wasLegGrounded;
    private int[] slipCooldown;
    private int[] stepCount;           // cumulative step count per leg (for event logging)
    private bool[] hasSteppedThisCycle; // per-leg flag reset each cycle (for cycle detection)

    // Body tracking
    private Vector3 lastBodyPos;
    private Quaternion lastBodyRot;

    // Cycle detection
    private List<CycleData> currentCycle;
    private int completedCycles;
    private int cycleStartFrame;

    // Summary metrics
    private int slopeFrames;
    private int noGroundFrames;
    private int slipEvents;
    private HashSet<string> uniqueContactPatterns;

    private class CycleData
    {
        public float time;
        public Vector3 bodyPos;
        public Vector3 bodyEuler;
        public float[] jointAngles;
        public bool[] legGrounded;
        public float velocity;
    }

    // ─────────────────────────────────────────────────────────────
    // Initialisation
    // ─────────────────────────────────────────────────────────────

    private void Start()
    {
        if (body == null) body = transform;
        BeginRun();
    }

    private void BeginRun()
    {
        if (runner == null || proc == null)
        {
            Debug.LogError("[ComprehensiveLogger] Missing references — assign runner and proc in the Inspector.");
            return;
        }

        legs = proc.GetLegArray();
        if (legs == null || legs.Length == 0)
        {
            Debug.LogError("[ComprehensiveLogger] No legs found on the procedural animation component.");
            return;
        }

        int numLegs = legs.Length;

        lastLegPos          = new Vector3[numLegs];
        wasLegGrounded      = new bool[numLegs];
        slipCooldown        = new int[numLegs];
        stepCount           = new int[numLegs];
        hasSteppedThisCycle = new bool[numLegs];

        for (int i = 0; i < numLegs; i++)
        {
            lastLegPos[i]     = legs[i].position;
            wasLegGrounded[i] = false;
        }

        lastBodyPos = body.position;
        lastBodyRot = body.rotation;

        currentCycle          = new List<CycleData>();
        completedCycles       = 0;
        cycleStartFrame       = 0;
        uniqueContactPatterns = new HashSet<string>();
        slopeFrames           = 0;
        noGroundFrames        = 0;
        slipEvents            = 0;

        Directory.CreateDirectory(LOG_DIR);
        string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");

        InitialiseFrameLog(timestamp);
        InitialiseEventLog(timestamp);
        InitialiseCycleLog(timestamp);

        startTime  = Time.time;
        frameCount = 0;
        isLogging  = true;

        Debug.Log($"[ComprehensiveLogger] Started logging — {numLegs} legs detected. Output: {LOG_DIR}");
    }

    // ─────────────────────────────────────────────────────────────
    // CSV Headers
    // ─────────────────────────────────────────────────────────────

    private void InitialiseFrameLog(string timestamp)
    {
        string path = Path.Combine(LOG_DIR, $"{FILE_PREFIX}_frames_{timestamp}.csv");
        frameWriter = new StreamWriter(path, false, Encoding.UTF8);

        var sb = new StringBuilder();
        sb.Append("frame,t,runnerIndex,");
        sb.Append("body_px,body_py,body_pz,");
        sb.Append("body_qx,body_qy,body_qz,body_qw,");
        sb.Append("body_pitch,body_roll,body_yaw,");
        sb.Append("body_vel,body_angvel,");
        sb.Append("terrain_slope,terrain_normal_x,terrain_normal_y,terrain_normal_z,ground_hit,");

        for (int i = 0; i < legs.Length; i++)
            sb.Append($"leg{i}_px,leg{i}_py,leg{i}_pz,leg{i}_grounded,leg{i}_moving,leg{i}_dist_ground,leg{i}_vel,");

        sb.Append("contact_pattern,");

        if (trackedJoints != null)
            for (int i = 0; i < trackedJoints.Length; i++)
                sb.Append($"joint{i}_pitch,joint{i}_roll,joint{i}_yaw,");

        sb.Append("support_polygon_area,stability_margin");

        frameWriter.WriteLine(sb.ToString());
    }

    private void InitialiseEventLog(string timestamp)
    {
        string path = Path.Combine(LOG_DIR, $"{FILE_PREFIX}_events_{timestamp}.csv");
        eventWriter = new StreamWriter(path, false, Encoding.UTF8);
        eventWriter.WriteLine("t,frame,event_type,leg_index,value,runnerIndex,details");
    }

    private void InitialiseCycleLog(string timestamp)
    {
        string path = Path.Combine(LOG_DIR, $"{FILE_PREFIX}_cycles_{timestamp}.csv");
        cycleWriter = new StreamWriter(path, false, Encoding.UTF8);
        cycleWriter.WriteLine("cycle_id,start_frame,end_frame,duration,avg_stride_length,avg_velocity,pitch_stddev,roll_stddev,unique_contact_patterns");
    }

    // ─────────────────────────────────────────────────────────────
    // Per-frame logging
    // ─────────────────────────────────────────────────────────────

    private void FixedUpdate()
    {
        if (logInFixedUpdate && isLogging)
            LogFrame(Time.fixedDeltaTime);
    }

    private void Update()
    {
        if (!logInFixedUpdate && isLogging)
            LogFrame(Time.deltaTime);
    }

    private void LogFrame(float dt)
    {
        if (dt <= 0f) return;

        float t        = Time.time - startTime;
        int runnerIdx  = runner != null ? runner.CurrentIndex : -1;

        // ── Body kinematics ──────────────────────────────────────
        Vector3    bodyPos  = body.position;
        Quaternion bodyRot  = body.rotation;
        Vector3    euler    = bodyRot.eulerAngles;

        float pitch = NormaliseAngle(euler.x);
        float roll  = NormaliseAngle(euler.z);
        float yaw   = NormaliseAngle(euler.y);

        Vector3 bodyVelVec = (bodyPos - lastBodyPos) / dt;
        float   bodySpeed  = bodyVelVec.magnitude;

        float angVel = Quaternion.Angle(lastBodyRot, bodyRot) / dt;

        // ── Terrain ──────────────────────────────────────────────
        LayerMask groundMask  = proc.GetLayerMask();
        Vector3   rayOrigin   = bodyPos + Vector3.up * rayStartHeight;
        bool      groundHit   = Physics.Raycast(rayOrigin, Vector3.down, out RaycastHit hit, groundRayLength, groundMask);

        float   slope         = 0f;
        Vector3 terrainNormal = Vector3.up;

        if (groundHit)
        {
            terrainNormal = hit.normal;
            slope = Vector3.Angle(terrainNormal, Vector3.up);
            if (slope > slopeThreshold)
            {
                slopeFrames++;
                LogEvent(t, "SLOPE", -1, slope, runnerIdx,
                    $"normal=({terrainNormal.x:F3},{terrainNormal.y:F3},{terrainNormal.z:F3})");
            }
        }
        else
        {
            noGroundFrames++;
            LogEvent(t, "NO_GROUND", -1, 0f, runnerIdx, "");
        }

        // ── Per-leg data ─────────────────────────────────────────
        var    sb              = new StringBuilder();
        string contactPattern  = "";
        var    groundedFeet    = new List<Vector3>();
        var    legGroundedSnap = new bool[legs.Length];

        sb.Append($"{frameCount},{t:F4},{runnerIdx},");
        sb.Append($"{bodyPos.x:F4},{bodyPos.y:F4},{bodyPos.z:F4},");
        sb.Append($"{bodyRot.x:F4},{bodyRot.y:F4},{bodyRot.z:F4},{bodyRot.w:F4},");
        sb.Append($"{pitch:F2},{roll:F2},{yaw:F2},");
        sb.Append($"{bodySpeed:F4},{angVel:F2},");
        sb.Append($"{slope:F2},{terrainNormal.x:F3},{terrainNormal.y:F3},{terrainNormal.z:F3},{(groundHit ? 1 : 0)},");

        for (int i = 0; i < legs.Length; i++)
        {
            Vector3 legPos = legs[i].position;
            bool isMoving = proc.IsLegMoving(i);
            float distGnd = proc.GetDistanceToGround(i);
            bool grounded = !isMoving && distGnd > 0f && distGnd <= plantedGroundDistance;

            Vector3 legVelVec = (legPos - lastLegPos[i]) / dt;
            float   legSpeed  = legVelVec.magnitude;

            // Slip detection
            if (slipCooldown[i] > 0) slipCooldown[i]--;

            if (grounded && legSpeed > slipVelocityThreshold && slipCooldown[i] == 0) // Leg is grounded but moving fast → slip event
            {
                slipEvents++;
                slipCooldown[i] = slipCooldownFrames;
                LogEvent(t, "SLIP", i, legSpeed, runnerIdx, $"distGround={distGnd:F3}");
            }

            // Step completion — transition from swing to stance
            if (!wasLegGrounded[i] && grounded)
            {
                stepCount[i]++;
                hasSteppedThisCycle[i] = true;
                LogEvent(t, "STEP_COMPLETE", i, stepCount[i], runnerIdx, $"pos=({legPos.x:F2},{legPos.y:F2},{legPos.z:F2})");
            }

            sb.Append($"{legPos.x:F4},{legPos.y:F4},{legPos.z:F4},");
            sb.Append($"{(grounded ? 1 : 0)},{(isMoving ? 1 : 0)},{distGnd:F4},{legSpeed:F4},");

            contactPattern += grounded ? "1" : "0";
            legGroundedSnap[i] = grounded;
            if (grounded) groundedFeet.Add(legPos);

            lastLegPos[i] = legPos;
            wasLegGrounded[i] = grounded;
        }

        sb.Append($"{contactPattern},");
        uniqueContactPatterns.Add(contactPattern);

        // ──  joint angles ─────────────────────────────────
        float[] jointAngles = null;
        if (trackedJoints != null && trackedJoints.Length > 0)
        {
            jointAngles = new float[trackedJoints.Length * 3];
            for (int i = 0; i < trackedJoints.Length; i++)
            {
                if (trackedJoints[i] == null) continue;
                Vector3 ja = trackedJoints[i].localEulerAngles;
                jointAngles[i * 3]     = NormaliseAngle(ja.x);
                jointAngles[i * 3 + 1] = NormaliseAngle(ja.y);
                jointAngles[i * 3 + 2] = NormaliseAngle(ja.z);
                sb.Append($"{jointAngles[i*3]:F2},{jointAngles[i*3+1]:F2},{jointAngles[i*3+2]:F2},");
            }
        }

        // ── Stability metrics ─────────────────────────────────────
        float supportArea     = CalculateSupportPolygonArea(groundedFeet);
        float stabilityMargin = CalculateStabilityMargin(groundedFeet, bodyPos);
        sb.Append($"{supportArea:F4},{stabilityMargin:F4}");

        frameWriter.WriteLine(sb.ToString());

        // ── Accumulate cycle data ─────────────────────────────────
        currentCycle.Add(new CycleData
        {
            time        = t,
            bodyPos     = bodyPos,
            bodyEuler   = new Vector3(pitch, yaw, roll),
            jointAngles = jointAngles,
            legGrounded = (bool[])legGroundedSnap.Clone(),
            velocity    = bodySpeed
        });

        // ── Cycle completion check ────────────────────────────────
        // A cycle is complete when every leg has stepped at least once since the last cycle boundary
        bool allStepped = true;
        for (int i = 0; i < legs.Length; i++)
            if (!hasSteppedThisCycle[i]) { allStepped = false; break; }

        if (allStepped && currentCycle.Count > 10)
        {
            AnalyseCycle();
            currentCycle.Clear();
            cycleStartFrame = frameCount + 1;
            for (int i = 0; i < legs.Length; i++)
                hasSteppedThisCycle[i] = false;
        }

        // ── Update state ──────────────────────────────────────────
        lastBodyPos = bodyPos;
        lastBodyRot = bodyRot;
        frameCount++;

        if (runner != null && runner.IsFinished)
            EndRun();
    }

    // ─────────────────────────────────────────────────────────────
    // Event logging
    // ─────────────────────────────────────────────────────────────

    private void LogEvent(float t, string type, int legIdx, float value, int runnerIdx, string details)
    {
        string safe = details.Replace(",", ";").Replace("\n", " ").Replace("\r", "");
        eventWriter.WriteLine($"{t:F4},{frameCount},{type},{legIdx},{value:F4},{runnerIdx},\"{safe}\"");
    }

    // ─────────────────────────────────────────────────────────────
    // Cycle analysis
    // ─────────────────────────────────────────────────────────────

    private void AnalyseCycle()
    {
        if (currentCycle.Count == 0) return;

        float duration  = currentCycle[currentCycle.Count - 1].time - currentCycle[0].time;
        if (duration <= 0f) return;

        // Average stride length and velocity
        float totalVel = 0f;
        foreach (var f in currentCycle) totalVel += f.velocity;
        float avgVel    = totalVel / currentCycle.Count;
        float avgStride = avgVel * duration;

        // Pose variance (standard deviation of pitch and roll)
        float pitchStd = CalculateStdDev(currentCycle, f => f.bodyEuler.x);
        float rollStd  = CalculateStdDev(currentCycle, f => f.bodyEuler.z);

        // Unique contact patterns within this cycle
        var patternsInCycle = new HashSet<string>();
        foreach (var f in currentCycle)
        {
            string p = "";
            foreach (bool g in f.legGrounded) p += g ? "1" : "0";
            patternsInCycle.Add(p);
        }

        cycleWriter.WriteLine(
            $"{completedCycles},{cycleStartFrame},{frameCount},{duration:F3}," +
            $"{avgStride:F4},{avgVel:F4}," +
            $"{pitchStd:F4},{rollStd:F4}," +
            $"{patternsInCycle.Count}");

        completedCycles++;
    }

    // ─────────────────────────────────────────────────────────────
    // Maths helpers
    // ─────────────────────────────────────────────────────────────

    private float CalculateStdDev(List<CycleData> data, Func<CycleData, float> selector)
    {
        if (data.Count < 2) return 0f;

        float mean = 0f;
        foreach (var d in data) mean += selector(d);
        mean /= data.Count;

        float variance = 0f;
        foreach (var d in data)
        {
            float diff = selector(d) - mean;
            variance += diff * diff;
        }
        return Mathf.Sqrt(variance / data.Count);
    }

    private float CalculateSupportPolygonArea(List<Vector3> feet)
    {
        if (feet.Count < 3) return 0f;

        // Shoelace formula on the xz plane
        float area = 0f;
        for (int i = 0; i < feet.Count; i++)
        {
            Vector3 a = feet[i];
            Vector3 b = feet[(i + 1) % feet.Count];
            area += (a.x * b.z) - (b.x * a.z);
        }
        return Mathf.Abs(area) * 0.5f;
    }

    private float CalculateStabilityMargin(List<Vector3> feet, Vector3 com)
    {
        if (feet.Count == 0) return -1f;

        Vector2 com2d = new Vector2(com.x, com.z);
        float minDist = float.MaxValue;

        for (int i = 0; i < feet.Count; i++)
        {
            Vector2 a = new Vector2(feet[i].x, feet[i].z);
            Vector2 b = new Vector2(feet[(i + 1) % feet.Count].x, feet[(i + 1) % feet.Count].z);

            float dist = PointToSegmentDistance(com2d, a, b);
            if (dist < minDist) minDist = dist;
        }
        return minDist;
    }

    private float PointToSegmentDistance(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float   t  = Mathf.Clamp01(Vector2.Dot(p - a, ab) / ab.sqrMagnitude);
        Vector2 closest = a + t * ab;
        return Vector2.Distance(p, closest);
    }

    private float NormaliseAngle(float angle)
    {
        while (angle >  180f) angle -= 360f;
        while (angle < -180f) angle += 360f;
        return angle;
    }

    // ─────────────────────────────────────────────────────────────
    // Shutdown
    // ─────────────────────────────────────────────────────────────

    private void EndRun()
    {
        if (!isLogging) return;
        isLogging = false;

        // Flush any partial cycle still in progress
        if (currentCycle.Count > 10)
            AnalyseCycle();

        // Summary entries in event log
        eventWriter.WriteLine($"#SUMMARY,TOTAL_FRAMES,-1,{frameCount},-1,");
        eventWriter.WriteLine($"#SUMMARY,SLOPE_FRAMES,-1,{slopeFrames},-1,");
        eventWriter.WriteLine($"#SUMMARY,NO_GROUND_FRAMES,-1,{noGroundFrames},-1,");
        eventWriter.WriteLine($"#SUMMARY,SLIP_EVENTS,-1,{slipEvents},-1,");
        eventWriter.WriteLine($"#SUMMARY,UNIQUE_CONTACT_PATTERNS,-1,{uniqueContactPatterns.Count},-1,");
        eventWriter.WriteLine($"#SUMMARY,COMPLETED_CYCLES,-1,{completedCycles},-1,");

        frameWriter?.Flush(); frameWriter?.Close();
        eventWriter?.Flush(); eventWriter?.Close();
        cycleWriter?.Flush(); cycleWriter?.Close();

        Debug.Log($"[ComprehensiveLogger] Run complete — {frameCount} frames, {completedCycles} cycles, {uniqueContactPatterns.Count} unique contact patterns.");
    }

    private void OnDestroy()
    {
        if (isLogging) EndRun();
    }
}