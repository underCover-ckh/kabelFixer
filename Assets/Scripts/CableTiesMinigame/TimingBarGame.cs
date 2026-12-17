using System;
using System.Collections;
using UnityEngine;

public class TimingBarGame : MonoBehaviour {
    [SerializeField] private MinigameTiesManager ties;
    [SerializeField] private MinigameTiesUI ui;

    [Header("Ulang Otomatis")]
    [Tooltip("Jeda (detik) setelah gagal sebelum ronde baru dimulai otomatis.")]
    [SerializeField, Min(0f)] private float autoRetryDelay = 1f;

    /// <summary>Dipanggil saat pemain berhasil memasukkan bar ke zona hijau.</summary>
    public event Action Won;

    /// <summary>Dipanggil saat pemain gagal (terlalu penuh / meleset).</summary>
    public event Action Lost;

    /// <summary>True selama minigame sedang berjalan (setelah Begin, sebelum Stop).</summary>
    public bool IsRunning { get; private set; }

    private float value;
    private bool isHolding;
    private bool isFinished;
    private Coroutine _retryRoutine;

    private void Awake() {
        // Hanya cari otomatis jika referensi di Inspector masih kosong.
        // Jangan menimpa referensi yang sudah diisi (UI biasanya ada di Canvas terpisah).
        if (ties == null)
            ties = GetComponent<MinigameTiesManager>();

        if (ties == null)
            ties = FindFirstObjectByType<MinigameTiesManager>();

        if (ui == null)
            ui = GetComponent<MinigameTiesUI>();

        if (ui == null)
            ui = FindFirstObjectByType<MinigameTiesUI>();
    }

    /// <summary>
    /// Memulai minigame. Dipanggil oleh pemicu setelah syarat titik di rak terpenuhi.
    /// </summary>
    public void Begin() {
        if (!HasRequiredReferences()) {
            enabled = false;
            return;
        }

        if (!enabled)
            enabled = true;

        StartGame();
    }

    /// <summary>
    /// Menghentikan minigame dan mengembalikan tampilannya ke kondisi awal.
    /// </summary>
    public void Stop() {
        CancelRetry();
        IsRunning = false;
        value = 0f;
        isHolding = false;
        isFinished = false;

        if (ui != null)
            ui.ResetFill();
    }

    private void CancelRetry() {
        if (_retryRoutine != null) {
            StopCoroutine(_retryRoutine);
            _retryRoutine = null;
        }
    }

    private bool HasRequiredReferences() {
        if (ties == null) {
            Debug.LogError("[TimingBarGame] MinigameTiesManager tidak ditemukan. " +
                           "Pasang komponennya di GameObject ini atau isi field 'Ties' di Inspector.", this);
            return false;
        }

        if (ui == null) {
            Debug.LogError("[TimingBarGame] MinigameTiesUI tidak ditemukan. " +
                           "Pasang komponennya di GameObject ini atau isi field 'Ui' di Inspector.", this);
            return false;
        }

        return true;
    }

    private void StartGame() {
        if (ties == null || ui == null)
            return;

        CancelRetry();

        value = 0f;
        isHolding = false;
        isFinished = false;
        IsRunning = true;

        // Membuat nilai ronde baru; UI otomatis tersinkron lewat event RoundGenerated.
        ties.NewRound();
        ui.SetFill(value);
    }

    private void Update() {
        if (!IsRunning || ties == null || ui == null)
            return;

        if (Input.GetKeyDown(KeyCode.R)) {
            StartGame();
            return;
        }

        if (isFinished)
            return;

        var round = ties.CurrentRound;

        if (Input.GetMouseButton(0)) {
            isHolding = true;
            value += round.fillSpeed * Time.deltaTime;

            if (value >= 1f) {
                value = 1f;
                ui.SetFill(value);
                Lose("Terlalu penuh!");
                return;
            }

            ui.SetFill(value);
        }

        if (isHolding && Input.GetMouseButtonUp(0)) {
            isHolding = false;

            if (value >= round.greenStart && value <= round.greenEnd)
                Win();
            else
                Lose($"Meleset! ({value * 100f:F0}%)");
        }
    }

    private void Win() {
        isFinished = true;
        CancelRetry();
        ui.ShowWin($"Tepat! ({value * 100f:F0}%)");
        Won?.Invoke();
    }

    private void Lose(string message) {
        isFinished = true;
        ui.ShowLose($"{message}\nMengulang otomatis...");
        Lost?.Invoke();

        // Mulai ronde baru otomatis setelah jeda singkat.
        CancelRetry();
        if (isActiveAndEnabled)
            _retryRoutine = StartCoroutine(AutoRetryRoutine());
    }

    private IEnumerator AutoRetryRoutine() {
        if (autoRetryDelay > 0f)
            yield return new WaitForSeconds(autoRetryDelay);

        _retryRoutine = null;

        if (IsRunning && isFinished)
            StartGame();
    }
}
