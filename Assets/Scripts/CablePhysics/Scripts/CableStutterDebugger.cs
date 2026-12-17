using System.Text;
using UnityEngine;

namespace CablePhysics
{
    /// <summary>
    /// Diagnostic & Telemetry Profiler untuk mendeteksi penyebab stutter/jitter
    /// antara PlayerInteract, Camera/GrabPoint, dan PhysicsCable Verlet solver.
    /// Pasang component ini pada GameObject yang sama dengan PhysicsCable.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CableStutterDebugger : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private PhysicsCable targetCable;
        [SerializeField] private Transform grabPointTransform;
        [SerializeField] private Transform playerRootTransform;

        [Header("Debug Settings")]
        [SerializeField] private bool logToConsoleOnSpike = true;
        [SerializeField] private float velocitySpikeThreshold = 12f; // m/s
        [SerializeField] private KeyCode dumpReportKey = KeyCode.F9;

        private Vector3 _lastGrabPointPos;
        private Vector3 _lastPointPos;
        private Vector3 _lastPlayerPos;

        private int _fixedUpdateCountThisFrame;
        private int _totalFrames;
        private int _zeroFixedFrames;
        private int _multiFixedFrames;
        private int _spikeCount;

        private float _maxPositionError;
        private float _maxPointJump;
        private float _accumulatedDeltaTime;

        private readonly StringBuilder _eventLog = new StringBuilder();

        private void Awake()
        {
            if (targetCable == null)
            {
                targetCable = GetComponent<PhysicsCable>();
            }
        }

        private void Start()
        {
            if (grabPointTransform != null)
                _lastGrabPointPos = grabPointTransform.position;

            if (playerRootTransform != null)
                _lastPlayerPos = playerRootTransform.position;
        }

        private void FixedUpdate()
        {
            _fixedUpdateCountThisFrame++;

            // 1. Cek pergerakan Player vs FixedUpdate (Mendeteksi CharacterController / Rigidbody desync)
            if (playerRootTransform != null)
            {
                float playerDelta = Vector3.Distance(playerRootTransform.position, _lastPlayerPos);
                _lastPlayerPos = playerRootTransform.position;
            }
        }

        private void Update()
        {
            if (Input.GetKeyDown(dumpReportKey))
            {
                PrintDiagnosticReport();
            }
        }

        private void LateUpdate()
        {
            _totalFrames++;
            _accumulatedDeltaTime += Time.unscaledDeltaTime;

            // 2. Deteksi ketidakseimbangan jumlah FixedUpdate per Render Frame (Penyebab utama stutter!)
            // Jika _fixedUpdateCountThisFrame == 0, berarti kabel diam di frame ini sementara kamera bergerak.
            // Jika _fixedUpdateCountThisFrame >= 2, berarti kabel melompat 2x lipat dalam 1 frame render.
            if (_fixedUpdateCountThisFrame == 0)
            {
                _zeroFixedFrames++;
            }
            else if (_fixedUpdateCountThisFrame > 1)
            {
                _multiFixedFrames++;
            }

            if (targetCable != null && grabPointTransform != null)
            {
                // Cari point terdekat dengan grabPoint sebagai sampel ujung yang dipegang
                Transform activePoint = GetClosestPointToGrab();

                if (activePoint != null)
                {
                    float frameDt = Mathf.Max(Time.deltaTime, 0.0001f);

                    // 3. Ukur jarak selisih antara posisi visual Point dan target tangan (Desync Lag)
                    float positionError = Vector3.Distance(activePoint.position, grabPointTransform.position);
                    if (positionError > _maxPositionError)
                    {
                        _maxPositionError = positionError;
                    }

                    // 4. Ukur lonjakan kecepatan mendadak pada Point kabel
                    float pointJump = Vector3.Distance(activePoint.position, _lastPointPos);
                    float pointSpeed = pointJump / frameDt;

                    if (pointJump > _maxPointJump)
                    {
                        _maxPointJump = pointJump;
                    }

                    if (pointSpeed > velocitySpikeThreshold && _lastPointPos != Vector3.zero)
                    {
                        _spikeCount++;
                        string msg = $"[Spike #{_spikeCount}] Frame {_totalFrames} | FixedSteps: {_fixedUpdateCountThisFrame} | " +
                                     $"PointSpeed: {pointSpeed:F2} m/s | DesyncError: {positionError:F4}m | " +
                                     $"GrabPointDelta: {Vector3.Distance(grabPointTransform.position, _lastGrabPointPos):F4}m";
                        
                        _eventLog.AppendLine(msg);
                        if (logToConsoleOnSpike)
                        {
                            Debug.LogWarning(msg, this);
                        }
                    }

                    _lastPointPos = activePoint.position;
                }

                _lastGrabPointPos = grabPointTransform.position;
            }

            // Reset counter untuk frame berikutnya
            _fixedUpdateCountThisFrame = 0;
        }

        private Transform GetClosestPointToGrab()
        {
            int count = targetCable.PointCount;
            Transform closest = null;
            float bestSqr = float.PositiveInfinity;

            for (int i = 0; i < count; i++)
            {
                Transform pt = targetCable.GetPoint(i);
                if (pt == null) continue;

                float sqr = (pt.position - grabPointTransform.position).sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    closest = pt;
                }
            }
            return closest;
        }

        [ContextMenu("Print Diagnostic Report")]
        public void PrintDiagnosticReport()
        {
            float zeroPercent = _totalFrames > 0 ? (_zeroFixedFrames / (float)_totalFrames) * 100f : 0f;
            float multiPercent = _totalFrames > 0 ? (_multiFixedFrames / (float)_totalFrames) * 100f : 0f;

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("==========================================================");
            sb.AppendLine("        CABLE STUTTER DIAGNOSTIC REPORT                   ");
            sb.AppendLine("==========================================================");
            sb.AppendLine($"Total Render Frames Analyzed : {_totalFrames}");
            sb.AppendLine($"Fixed Timestep Setting       : {Time.fixedDeltaTime:F4}s ({(1f / Time.fixedDeltaTime):F1} Hz)");
            sb.AppendLine($"0-Physics-Step Frames        : {_zeroFixedFrames} ({zeroPercent:F1}%) -> Penyebab micro-freeze saat kamera gerak");
            sb.AppendLine($"Multi-Physics-Step Frames    : {_multiFixedFrames} ({multiPercent:F1}%) -> Penyebab titik melompat 2x lipat");
            sb.AppendLine($"Max Hand-to-Point Desync     : {_maxPositionError:F4} m");
            sb.AppendLine($"Max Single-Frame Point Jump  : {_maxPointJump:F4} m");
            sb.AppendLine($"Velocity Spikes Detected     : {_spikeCount}");
            sb.AppendLine("----------------------------------------------------------");
            sb.AppendLine("REKOMENDASI PERBAIKAN BERDASARKAN DATA:");

            if (zeroPercent > 15f)
            {
                sb.AppendLine("-> [CRITICAL] Terdeteksi banyak frame tanpa FixedUpdate (0-Step).");
                sb.AppendLine("   Penyebab: Player/Kamera bergerak di Update/LateUpdate (60-144Hz),");
                sb.AppendLine("   sedangkan PhysicsCable berjalan di FixedUpdate (50Hz).");
                sb.AppendLine("   Solusi: Pisahkan simulasi fisika (FixedUpdate) dengan visual/grab (LateUpdate),");
                sb.AppendLine("   atau kunci posisi Point yang dipegang di LateUpdate setelah kamera selesai gerak.");
            }

            if (_maxPositionError > 0.05f)
            {
                sb.AppendLine("-> [WARNING] Desync tinggi antara GrabPoint tangan dan Point kabel.");
                sb.AppendLine("   Penyebab: SolveLengths() / SolveCollisions() menarik balik Point setelah ApplyGrab(),");
                sb.AppendLine("   atau CinemachineBrain / FirstPersonController update setelah kabel.");
            }

            if (_eventLog.Length > 0)
            {
                sb.AppendLine("----------------------------------------------------------");
                sb.AppendLine("LOG SPIKE TERAKHIR:");
                sb.Append(_eventLog.ToString());
            }
            sb.AppendLine("==========================================================");

            Debug.Log(sb.ToString(), this);
        }

        private void OnGUI()
        {
            GUI.Box(new Rect(15, 15, 340, 115), "Cable Stutter Live Profiler [F9: Full Report]");
            GUI.Label(new Rect(25, 40, 320, 20), $"Fixed Steps / Frame : {_fixedUpdateCountThisFrame}");
            GUI.Label(new Rect(25, 60, 320, 20), $"Max Hand Desync     : {_maxPositionError:F4} m");
            GUI.Label(new Rect(25, 80, 320, 20), $"Velocity Spikes     : {_spikeCount}");
            GUI.Label(new Rect(25, 100, 320, 20), $"0-Step Frames       : {_zeroFixedFrames} / {_totalFrames}");
        }
    }
}
