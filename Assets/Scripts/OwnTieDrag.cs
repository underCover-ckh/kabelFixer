using System;
using System.Collections.Generic;
using CablePhysics;
using UnityEngine;
using UnityEngine.InputSystem;

// Pasang di RackServer atau GameObject induk kabel.
// Hanya titik yang punya pasangan Tie yang bisa di-drag.
// Titik dianggap berhasil jika dilepas di Tie miliknya sendiri.
// Setelah titik ke-requiredCount terpasang, OnCompleted dipicu (tanpa otomatis
// menempelkan sisa titik). MinigameTiesTrigger memakai jumlah titik yang menempel
// untuk memunculkan minigame cable tie.
public class OwnTieDrag : MonoBehaviour {
    [Tooltip("Kamera yang dipakai rak. Kosongkan untuk memakai Camera.main.")]
    [SerializeField] private Camera targetCamera;

    [Tooltip("Jarak (meter) dari garis pandang ke titik agar titik bisa diambil.")]
    [SerializeField, Min(0.01f)] private float pickRadius = 0.08f;

    [Tooltip("Jarak maksimum (meter) pemilihan titik dari kamera.")]
    [SerializeField, Min(0.1f)] private float pickMaxDistance = 10f;

    [Tooltip("Jumlah titik yang harus berhasil ditempatkan di Tie miliknya sebelum OnCompleted dipicu.")]
    [SerializeField, Min(1)] private int requiredCount = 3;

    public event Action<int, int> OnProgress;   // (sekarang, dibutuhkan)
    public event Action OnCompleted;

    public struct Candidate {
        public readonly CableTidyController Ctrl;
        public readonly Transform Point;
        public readonly Transform Tie;
        public readonly Vector3 Target;   // posisi tujuan saat dilepas (Tie + offset)

        public Candidate(CableTidyController ctrl, Transform point, Transform tie, Vector3 target) {
            Ctrl = ctrl;
            Point = point;
            Tie = tie;
            Target = target;
        }
    }

    public int PlacedCount => _placed.Count;
    public bool IsCompleted => _placed.Count >= requiredCount;
    public Transform CurrentPoint => _point;
    public CableTidyController CurrentController => _ctrl;
    public Camera ActiveCamera => Cam;
    public float PickRadius => pickRadius;
    public float PickMaxDistance => pickMaxDistance;

    public bool IsPlaced(Transform point) => _placed.Contains(point);

    private readonly HashSet<Transform> _placed = new HashSet<Transform>();
    private bool _completionInvoked;

    private CableTidyController _ctrl;
    private Transform _point;
    private Plane _dragPlane;

    private Camera Cam => targetCamera != null ? targetCamera : Camera.main;

    private void Update() {
        Camera cam = Cam;

        if (cam == null || Mouse.current == null) {
            return;
        }

        if (_point == null) {
            if (Mouse.current.leftButton.wasPressedThisFrame) {
                TryPick(cam);
            }

            return;
        }

        Vector3 world = MouseOnDragPlane(cam);
        _ctrl.Cable.HoldPointAt(_point, world);

        if (Mouse.current.leftButton.wasReleasedThisFrame) {
            Drop(world);
        }
    }

    // Semua titik yang saat ini bisa di-drag: titik interior, belum terpasang, dan punya Tie sendiri.
    public List<Candidate> GetCandidates() {
        var list = new List<Candidate>();

        foreach (CableTidyController c in FindObjectsByType<CableTidyController>(FindObjectsSortMode.None)) {
            if (c == null || !c.isActiveAndEnabled || c.IsTidied || c.Cable == null) {
                continue;
            }

            Transform[] pts = c.Cable.GetPointsCached();

            if (pts == null) {
                continue;
            }

            for (int i = 1; i < pts.Length - 1; i++) {
                Transform pt = pts[i];

                if (pt == null || c.Cable.IsConfiguredHeldIndex(i)) {
                    continue;
                }

                if (IsPlaced(pt) || c.IsSnapped(pt)) {
                    continue;
                }

                if (!c.TryGetOwnTie(pt, out Transform tie)) {
                    continue;
                }

                list.Add(new Candidate(c, pt, tie, tie.position + c.TieOffset));
            }
        }

        return list;
    }

    private void TryPick(Camera cam) {
        Ray ray = cam.ScreenPointToRay(Mouse.current.position.ReadValue());

        Candidate? best = null;
        float bestDist = pickRadius;

        foreach (Candidate c in GetCandidates()) {
            Vector3 to = c.Point.position - ray.origin;
            float along = Vector3.Dot(to, ray.direction);

            if (along < 0f || along > pickMaxDistance) {
                continue;
            }

            float perp = Vector3.Cross(ray.direction, to).magnitude;

            if (perp < bestDist) {
                bestDist = perp;
                best = c;
            }
        }

        if (best == null) {
            return;
        }

        _ctrl = best.Value.Ctrl;
        _point = best.Value.Point;
        _ctrl.Unsnap(_point);

        // Bidang drag sejajar layar, melewati titik saat diambil.
        _dragPlane = new Plane(-cam.transform.forward, _point.position);
    }

    private Vector3 MouseOnDragPlane(Camera cam) {
        Ray ray = cam.ScreenPointToRay(Mouse.current.position.ReadValue());

        if (_dragPlane.Raycast(ray, out float enter)) {
            return ray.GetPoint(enter);
        }

        return _point.position;
    }

    private void Drop(Vector3 world) {
        bool ok = _ctrl.TrySnapToOwnTie(_point, world);

        if (ok) {
            if (_placed.Add(_point)) {
                OnProgress?.Invoke(_placed.Count, requiredCount);

                if (IsCompleted && !_completionInvoked) {
                    _completionInvoked = true;
                    Debug.Log("[OwnTieDrag] Titik yang dibutuhkan sudah terpasang.", this);
                    OnCompleted?.Invoke();
                }
            }
        } else {
            _ctrl.Cable.ReleasePoint(_point);
            _ctrl.Unsnap(_point);
            OnProgress?.Invoke(_placed.Count, requiredCount);
        }

        _point = null;
        _ctrl = null;
    }

    // Menempelkan semua titik yang punya Tie di seluruh kabel rak ke Tie miliknya.
    public void SnapAllOwnTies() {
        int total = 0;

        foreach (CableTidyController c in FindObjectsByType<CableTidyController>(FindObjectsSortMode.None)) {
            if (c == null || !c.isActiveAndEnabled || c.IsTidied) {
                continue;
            }

            total += c.SnapAllOwnTies();
        }

        Debug.Log($"[OwnTieDrag] {total} titik tambahan ditempel ke Tie miliknya.", this);
    }
}