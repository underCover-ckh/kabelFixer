using System;
using UnityEngine;

public class MinigameTiesManager : MonoBehaviour {
    [Header("Kecepatan Bar (per detik)")]
    [SerializeField] private float fillSpeedMin = 0.5f;
    [SerializeField] private float fillSpeedMax = 1.2f;

    [Header("Lebar Zona Hijau (0-1)")]
    [SerializeField] private float zoneWidthMin = 0.08f;
    [SerializeField] private float zoneWidthMax = 0.20f;

    [Header("Posisi Awal Zona Hijau (0-1)")]
    [SerializeField] private float zoneStartMin = 0.2f;
    [SerializeField] private float zoneStartMax = 0.8f;

    public struct RoundData {
        public float fillSpeed;
        public float greenStart;
        public float greenEnd;
    }

    /// <summary>Nilai ronde yang sedang berjalan.</summary>
    public RoundData CurrentRound { get; private set; }

    /// <summary>Dipanggil setiap kali ronde baru dibuat.</summary>
    public event Action RoundGenerated;

    /// <summary>
    /// Membuat nilai acak untuk ronde baru, lalu memberi tahu UI.
    /// </summary>
    public void NewRound() {
        RoundData round;

        round.fillSpeed = UnityEngine.Random.Range(fillSpeedMin, fillSpeedMax);

        // Pastikan lebar zona dan posisi awalnya selalu valid di rentang 0-1.
        float width = Mathf.Clamp(UnityEngine.Random.Range(zoneWidthMin, zoneWidthMax), 0.01f, 1f);

        float startMin = Mathf.Clamp01(Mathf.Min(zoneStartMin, zoneStartMax));
        float startMax = Mathf.Clamp01(Mathf.Max(zoneStartMin, zoneStartMax));
        float maxStart = Mathf.Min(startMax, 1f - width);

        // Jika maxStart <= startMin (zona mentok ujung kanan), pakai startMin.
        round.greenStart = maxStart > startMin
            ? UnityEngine.Random.Range(startMin, maxStart)
            : startMin;

        round.greenStart = Mathf.Clamp(round.greenStart, 0f, 1f - width);
        round.greenEnd = round.greenStart + width;

        CurrentRound = round;
        RoundGenerated?.Invoke();
    }
}