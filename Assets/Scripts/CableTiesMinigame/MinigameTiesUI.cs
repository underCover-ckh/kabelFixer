using UnityEngine;
using UnityEngine.UI;
using TMPro;

public class MinigameTiesUI : MonoBehaviour {
    [Header("Sumber Data")]
    [SerializeField] private MinigameTiesManager ties;   // Otomatis diambil jika kosong

    [Header("Referensi")]
    [SerializeField] private Image fillBar;              // Image (Filled) biru
    [SerializeField] private RectTransform greenZone;    // Area hijau
    [SerializeField] private TextMeshProUGUI resultText; // Teks hasil

    [Header("Warna Hasil")]
    [SerializeField] private Color winColor = new Color(0.2f, 0.85f, 0.4f);
    [SerializeField] private Color loseColor = new Color(1f, 0.3f, 0.3f);

    private Color defaultFillColor;

    private void Awake() {
        ResolveTies();

        if (fillBar != null)
            defaultFillColor = fillBar.color;
    }

    private void OnEnable() {
        ResolveTies();

        if (ties != null) {
            // Cegah langganan ganda jika komponen sempat di-disable lalu di-enable lagi.
            ties.RoundGenerated -= SyncWithTies;
            ties.RoundGenerated += SyncWithTies;
        }
    }

    private void OnDisable() {
        if (ties != null)
            ties.RoundGenerated -= SyncWithTies;
    }

    private void ResolveTies() {
        if (ties == null)
            ties = GetComponent<MinigameTiesManager>();

        if (ties == null)
            ties = FindFirstObjectByType<MinigameTiesManager>();
    }

    /// <summary>
    /// Menyamakan tampilan bar dengan nilai ronde dari MinigameTiesManager.
    /// </summary>
    public void SyncWithTies() {
        if (ties == null)
            return;

        var round = ties.CurrentRound;

        // Posisi zona hijau mengikuti greenStart dan greenEnd
        if (greenZone != null) {
            greenZone.anchorMin = new Vector2(round.greenStart, 0f);
            greenZone.anchorMax = new Vector2(round.greenEnd, 1f);
            greenZone.offsetMin = Vector2.zero;
            greenZone.offsetMax = Vector2.zero;
        }

        ResetFill();
    }

    public void SetFill(float value) {
        if (fillBar == null)
            return;

        fillBar.fillAmount = Mathf.Clamp01(value);
    }

    public void ResetFill() {
        if (fillBar != null) {
            fillBar.fillAmount = 0f;
            fillBar.color = defaultFillColor;
        }

        if (resultText != null)
            resultText.text = "Tahan klik kiri...";
    }

    public void ShowWin(string message) {
        if (fillBar != null)
            fillBar.color = winColor;

        if (resultText != null)
            resultText.text = message;
    }

    public void ShowLose(string message) {
        if (fillBar != null)
            fillBar.color = loseColor;

        if (resultText != null)
            resultText.text = message;
    }
}
