using UnityEngine;
using UnityEngine.SceneManagement;

public class Menu : MonoBehaviour
{
    public GameObject SettingsPanel;
    public GameObject CreditsPanel;
    public GameObject TutorialPanel;

    public AudioSource MusicSource;
    public AudioSource SFXSource;

    private const string MUSIC_MUTED_KEY = "MusicMuted";

    void Start()
    {
        SettingsPanel.SetActive(false);
        CreditsPanel.SetActive(false);
        TutorialPanel.SetActive(false);

        bool isMuted = PlayerPrefs.GetInt(MUSIC_MUTED_KEY, 0) == 1;
        MusicSource.mute = isMuted;

        if (!MusicSource.isPlaying)
        {
            MusicSource.loop = true;
            MusicSource.Play();
        }
    }

    public void StartGame()
    {
        SceneManager.LoadScene("GameScene");
    }

    public void OpenSettings() 
    { 
        PlayButtonClickSound(); SettingsPanel.SetActive(true); 
        }

    public void CloseSettings() 
    { 
        PlayButtonClickSound(); SettingsPanel.SetActive(false); 
        }

    public void OpenCredits() 
    { 
        PlayButtonClickSound(); CreditsPanel.SetActive(true); 
        }

    public void CloseCredits() 
    { 
        PlayButtonClickSound(); CreditsPanel.SetActive(false); 
        }

    public void OpenTutorial() 
    { 
        PlayButtonClickSound(); TutorialPanel.SetActive(true); 
        }

    public void CloseTutorial() 
    { 
        PlayButtonClickSound(); TutorialPanel.SetActive(false); 
        }

    public void PlayButtonClickSound()
    {
        if (SFXSource != null && SFXSource.clip != null)
            SFXSource.PlayOneShot(SFXSource.clip);
    }

    public void MusicOn()
    {
        MusicSource.mute = false;
        PlayerPrefs.SetInt(MUSIC_MUTED_KEY, 0);
    }

    public void MusicOff()
    {
        MusicSource.mute = true;
        PlayerPrefs.SetInt(MUSIC_MUTED_KEY, 1);
    }
}
