using UnityEngine;
using UnityEngine.SceneManagement;

public class GameCanvasController : MonoBehaviour
{
    [Header("UI Panels")]
    public GameObject pausedGamePanel;

    private bool isPaused = false;

    void Start()
    {
        // Oyun başlarken pause paneli kapalı olsun
        pausedGamePanel.SetActive(false);
        Time.timeScale = 1f;
    }

    // --------------------
    // PAUSE
    // --------------------
    public void PauseGame()
    {
        if (isPaused) return;

        isPaused = true;
        pausedGamePanel.SetActive(true);
        Time.timeScale = 0f;
    }

    // --------------------
    // RESUME
    // --------------------
    public void ResumeGame()
    {
        isPaused = false;
        pausedGamePanel.SetActive(false);
        Time.timeScale = 1f;
    }

    // --------------------
    // QUIT TO MENU
    // --------------------
    public void QuitToMenu()
    {
        Time.timeScale = 1f; // ÇOK ÖNEMLİ
        SceneManager.LoadScene("MainMenuScene");
    }
}
