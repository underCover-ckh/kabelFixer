using System.Collections;
using CablePhysics;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

public sealed class UntangleLevelManager : MonoBehaviour {
    [SerializeField] private PhysicsCable[] _cables;
    [SerializeField] private CableSocket[] _targetSockets;
    [SerializeField] private Behaviour[] _inputToDisable;   // misal MouseCableGrabber dan MidPointGrab
    [SerializeField] private float _scrambleDuration = 1.5f;
    [SerializeField] private float _scrambleStrength = 0.4f;
    [SerializeField, Min(0f)] private float _scrambleSpeed = 4f;
    [SerializeField] private float _settleTime = 0.5f;
    [SerializeField] private float _overlapTolerance = 0.002f;

    [Header("ReTangle")]
    [Tooltip("Opsional. Tombol UI yang memanggil Retangle().")]
    [SerializeField] private Button _retangleButton;
    [Tooltip("Jeda (detik) setelah tombol ditekan sebelum acak ulang dimulai, agar pemain sempat melepas tangan.")]
    [SerializeField, Min(0f)] private float _retangleDelay = 0f;

    public UnityEvent OnLevelCompleted;
    public UnityEvent OnRetangle;

    private Vector3[][] _restPositions;
    private Coroutine _scrambleRoutine;
    private bool _scrambling;
    private bool _finished;
    private float _stableTimer;

    public bool IsScrambling => _scrambling;
    public bool IsFinished => _finished;

    // Jumlah socket target yang belum terisi port yang benar.
    // Dipakai untuk diagnosa "sorting belum selesai".
    public int RemainingSocketCount {
        get {
            if (_targetSockets == null) {
                return 0;
            }

            int remaining = 0;

            foreach (CableSocket socket in _targetSockets) {
                if (socket == null || !socket.IsCorrectlyOccupied) {
                    remaining++;
                }
            }

            return remaining;
        }
    }

    private void OnEnable() {
        if (_retangleButton != null) {
            _retangleButton.onClick.AddListener(Retangle);
        }
    }

    private void OnDisable() {
        if (_retangleButton != null) {
            _retangleButton.onClick.RemoveListener(Retangle);
        }
    }

    private IEnumerator Start() {
        // Simpan layout rapi sebagai referensi scramble.
        _restPositions = new Vector3[_cables.Length][];

        for (int c = 0; c < _cables.Length; c++) {
            int n = _cables[c].PointCount;
            _restPositions[c] = new Vector3[n];

            for (int k = 0; k < n; k++) {
                _restPositions[c][k] = _cables[c].GetPoint(k).position;
            }
        }

        _scrambleRoutine = StartCoroutine(Scramble());
        yield return _scrambleRoutine;
        _scrambleRoutine = null;
    }

    private void Update() {
        if (_finished || _scrambling) {
            return;
        }

        _stableTimer = IsSolved() ? _stableTimer + Time.deltaTime : 0f;

        if (_stableTimer >= _settleTime) {
            Complete();
        }
    }

    // Dipanggil tombol ReTangle. Melepas semua sambungan, membuka input,
    // lalu mengacak ulang kabel dari layout awal.
    public void Retangle() {
        if (_restPositions == null) {
            // Start belum berjalan. Tidak ada layout awal untuk diacak.
            return;
        }

        if (_scrambleRoutine != null) {
            StopCoroutine(_scrambleRoutine);
            _scrambleRoutine = null;
        }

        _finished = false;
        _stableTimer = 0f;
        _scrambling = true;

        SetInputEnabled(true);
        ResetCablesForRetangle();

        OnRetangle?.Invoke();

        _scrambleRoutine = StartCoroutine(RetangleRoutine());
    }

    private IEnumerator RetangleRoutine() {
        if (_retangleDelay > 0f) {
            yield return new WaitForSeconds(_retangleDelay);
        }

        yield return Scramble();
        _scrambleRoutine = null;
    }

    // Melepas ujung dari socket, melepas snap Tie, dan mengembalikan kabel
    // ke posisi menjuntai awal. Dipanggil sebelum acak ulang.
    private void ResetCablesForRetangle() {
        for (int c = 0; c < _cables.Length; c++) {
            PhysicsCable cable = _cables[c];

            if (cable == null) {
                continue;
            }

            int last = cable.PointCount - 1;
            cable.DetachEndpoint(0);
            cable.DetachEndpoint(last);

            CableTidyController tidy = cable.GetComponent<CableTidyController>();

            if (tidy != null && tidy.IsTidied) {
                tidy.Untidy();
            }

            cable.ReleaseAllHeld();
        }
    }

    private IEnumerator Scramble() {
        float t = 0f;

        // Tahan titik tengah dan gerakkan dengan noise agar saling menyilang.
        // Hold lunak mencegah titik melompat menembus kabel lain.
        while (t < _scrambleDuration) {
            for (int c = 0; c < _cables.Length; c++) {
                PhysicsCable cable = _cables[c];
                int n = _restPositions[c].Length;

                for (int k = 1; k < n - 1; k++) {
                    float seed = c * 17.3f + k * 3.1f;
                    Vector3 offset = new Vector3(
                        Mathf.PerlinNoise(seed, t * 2f) - 0.5f,
                        0f,
                        Mathf.PerlinNoise(seed + 100f, t * 2f) - 0.5f) * (2f * _scrambleStrength);

                    cable.HoldPointSoft(cable.GetPoint(k), _restPositions[c][k] + offset, _scrambleSpeed);
                }
            }

            t += Time.deltaTime;
            yield return null;
        }

        foreach (PhysicsCable cable in _cables) {
            cable.ReleaseAllHeld();
        }

        _scrambling = false;
    }

    private bool IsSolved() {
        // 1. Semua kabel tidur: kedua ujung terpasang dan diam.
        foreach (PhysicsCable cable in _cables) {
            if (!cable.IsSleeping) {
                return false;
            }
        }

        // 2. Semua socket target terisi dengan port yang cocok.
        foreach (CableSocket socket in _targetSockets) {
            if (!IsSocketCorrect(socket)) {
                return false;
            }
        }

        // 3. Tidak ada tumpang-tindih antar kabel.
        var manager = CableSimulationManager.Instance;

        if (manager != null && manager.CountOverlaps(_overlapTolerance, out _) > 0) {
            return false;
        }

        return true;
    }

    private static bool IsSocketCorrect(CableSocket socket) {
        return socket != null && socket.IsCorrectlyOccupied;
    }

    private void Complete() {
        _finished = true;
        SetInputEnabled(false);
        OnLevelCompleted.Invoke();
    }

    private void SetInputEnabled(bool enabled) {
        foreach (Behaviour input in _inputToDisable) {
            if (input != null) {
                input.enabled = enabled;
            }
        }
    }
}