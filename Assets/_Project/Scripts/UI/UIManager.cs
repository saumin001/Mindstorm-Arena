using UnityEngine;
using UnityEngine.UI;
using TMPro;
using InnerDuel;
using InnerDuel.Characters;

namespace InnerDuel.UI
{
    public class UIManager : MonoBehaviour
    {
        [Header("Intro UI")]
        public GameObject introPanel;
        public TextMeshProUGUI introText;
        public string[] introQuotes = {
            "Hôm nay là một ngày dài... tâm trí tôi không thể yên định.",
            "Cuộc chiến nội tâm không phải để tiêu diệt, mà để tìm thấy sự cân bằng.",
            "Giữa hai thái cực, đâu là con đường dẫn đến hòa hợp?"
        };
        
        [Header("Gameplay UI")]
        public GameObject gameplayPanel;
        public HealthBar player1HealthBar;
        public HealthBar player2HealthBar;
        public TextMeshProUGUI player1Name;
        public TextMeshProUGUI player2Name;
        
        [Header("Ending UI")]
        public GameObject endingPanel;
        public TextMeshProUGUI endingText;
        public TextMeshProUGUI harmonyText;
        public string[] harmonyQuotes = {
            "Sự cân bằng không phải là đích đến, đó là một hành trình.",
            "Chiến thắng bản thân là chiến thắng hiển hách nhất.",
            "Hòa hợp không phải là sự giống nhau, mà là sự bổ sung cho nhau.",
            "Từ đối đầu đến thấu hiểu, đó chính là sự trưởng thành."
        };
        
        [Header("Effects")]
        public Animator screenFadeAnimator;
        public ParticleSystem harmonyParticles;
        
        private InnerCharacterController player1;
        private InnerCharacterController player2;
        private TextMeshProUGUI player1SkillStatus;
        private TextMeshProUGUI player2SkillStatus;
        private TextMeshProUGUI skillEventText;
        private float skillEventHideTime;
        
        private void Start()
        {
            InitializeUI();
            HideAllPanels();
        }
        
        public void InitializeWithPlayers(InnerCharacterController p1, InnerCharacterController p2)
        {
            Debug.Log($"[UIManager] InitializeWithPlayers called - p1={p1?.name}, p2={p2?.name}");

            UnsubscribeSkillEvents();
            
            player1 = p1;
            player2 = p2;
            EnsureSkillStatusUI();
            SubscribeSkillEvents();
            
            // Setup character names
            if (player1 != null && player1Name != null && player1.characterData != null)
            {
                player1Name.text = player1.characterData.characterName;
            }
            
            if (player2 != null && player2Name != null && player2.characterData != null)
            {
                player2Name.text = player2.characterData.characterName;
            }
            
            // Setup health bars for InnerCharacterController
            if (player1 != null && player1HealthBar != null)
            {
                player1HealthBar.SetMaxHealth(player1.MaxHealth);
                player1HealthBar.BindToCharacter(player1);
                player1.healthBar = player1HealthBar;
            }
            
            if (player2 != null && player2HealthBar != null)
            {
                player2HealthBar.SetMaxHealth(player2.MaxHealth);
                player2HealthBar.BindToCharacter(player2);
                player2.healthBar = player2HealthBar;
            }

            RefreshSkillStatusUI();
        }

        private void OnDestroy()
        {
            UnsubscribeSkillEvents();
        }
        
        private void InitializeUI()
        {
            // Initial setup - will be reinforced by InitializeWithPlayers call
        }
        
        private void HideAllPanels()
        {
            if (introPanel != null) introPanel.SetActive(false);
            if (gameplayPanel != null) gameplayPanel.SetActive(false);
            if (endingPanel != null) endingPanel.SetActive(false);
        }
        
        public void ShowIntroText()
        {
            HideAllPanels();
            
            if (introPanel != null)
            {
                introPanel.SetActive(true);
                
                if (introText != null)
                {
                    string randomQuote = introQuotes[Random.Range(0, introQuotes.Length)];
                    introText.text = randomQuote;
                    
                    // Start typewriter effect
                    StartCoroutine(TypewriterEffect(introText, randomQuote));
                }
            }
        }
        
        public void HideIntroText()
        {
            if (introPanel != null)
            {
                introPanel.SetActive(false);
            }
        }
        
        public void ShowGameplayUI()
        {
            HideAllPanels();
            
            if (gameplayPanel != null)
            {
                gameplayPanel.SetActive(true);
            }
        }
        
        public void UpdateGameplayUI()
        {
            // Update health bars are handled by HealthBar components
            RefreshSkillStatusUI();

            if (skillEventText != null && skillEventText.gameObject.activeSelf && Time.unscaledTime >= skillEventHideTime)
            {
                skillEventText.gameObject.SetActive(false);
            }
        }

        private void EnsureSkillStatusUI()
        {
            Transform parent = gameplayPanel != null ? gameplayPanel.transform : transform;

            if (player1SkillStatus == null)
            {
                player1SkillStatus = CreateRuntimeText(
                    "Player1SkillStatus",
                    parent,
                    new Vector2(0f, 1f),
                    new Vector2(0f, 1f),
                    new Vector2(32f, -92f),
                    new Vector2(520f, 46f),
                    TextAlignmentOptions.TopLeft,
                    20f);
            }

            if (player2SkillStatus == null)
            {
                player2SkillStatus = CreateRuntimeText(
                    "Player2SkillStatus",
                    parent,
                    new Vector2(1f, 1f),
                    new Vector2(1f, 1f),
                    new Vector2(-32f, -92f),
                    new Vector2(520f, 46f),
                    TextAlignmentOptions.TopRight,
                    20f);
            }

            if (skillEventText == null)
            {
                skillEventText = CreateRuntimeText(
                    "SkillFragmentEventText",
                    parent,
                    new Vector2(0.5f, 1f),
                    new Vector2(0.5f, 1f),
                    new Vector2(0f, -145f),
                    new Vector2(760f, 60f),
                    TextAlignmentOptions.Center,
                    28f);
                skillEventText.fontStyle = FontStyles.Bold;
                skillEventText.color = new Color(0.8f, 0.95f, 1f, 1f);
                skillEventText.gameObject.SetActive(false);
            }
        }

        private static TextMeshProUGUI CreateRuntimeText(
            string objectName,
            Transform parent,
            Vector2 anchor,
            Vector2 pivot,
            Vector2 anchoredPosition,
            Vector2 size,
            TextAlignmentOptions alignment,
            float fontSize)
        {
            GameObject textObject = new GameObject(
                objectName,
                typeof(RectTransform),
                typeof(CanvasRenderer),
                typeof(TextMeshProUGUI));
            textObject.transform.SetParent(parent, false);

            RectTransform rect = textObject.GetComponent<RectTransform>();
            rect.anchorMin = anchor;
            rect.anchorMax = anchor;
            rect.pivot = pivot;
            rect.anchoredPosition = anchoredPosition;
            rect.sizeDelta = size;

            TextMeshProUGUI text = textObject.GetComponent<TextMeshProUGUI>();
            if (TMP_Settings.defaultFontAsset != null)
            {
                text.font = TMP_Settings.defaultFontAsset;
            }
            text.fontSize = fontSize;
            text.alignment = alignment;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.richText = true;
            text.raycastTarget = false;
            return text;
        }

        private void SubscribeSkillEvents()
        {
            if (player1 != null)
            {
                player1.OnSkillStateChanged += RefreshSkillStatusUI;
                player1.OnSkillFeedback += HandleSkillFeedback;
            }

            if (player2 != null)
            {
                player2.OnSkillStateChanged += RefreshSkillStatusUI;
                player2.OnSkillFeedback += HandleSkillFeedback;
            }
        }

        private void UnsubscribeSkillEvents()
        {
            if (player1 != null)
            {
                player1.OnSkillStateChanged -= RefreshSkillStatusUI;
                player1.OnSkillFeedback -= HandleSkillFeedback;
            }

            if (player2 != null)
            {
                player2.OnSkillStateChanged -= RefreshSkillStatusUI;
                player2.OnSkillFeedback -= HandleSkillFeedback;
            }
        }

        private void RefreshSkillStatusUI()
        {
            if (player1SkillStatus != null)
            {
                player1SkillStatus.text = BuildSkillStatusText(player1, "P1");
            }

            if (player2SkillStatus != null)
            {
                player2SkillStatus.text = BuildSkillStatusText(player2, "P2");
            }
        }

        private static string BuildSkillStatusText(InnerCharacterController player, string label)
        {
            if (player == null)
            {
                return string.Empty;
            }

            return $"<b>{label}</b>  {FormatSkill(player, 1)}  {FormatSkill(player, 2)}  {FormatSkill(player, 3)}";
        }

        private static string FormatSkill(InnerCharacterController player, int skillNumber)
        {
            string key = player.GetSkillKeyLabel(skillNumber);
            return player.IsSkillUnlocked(skillNumber)
                ? $"<color=#63FF8A>[{key}: S{skillNumber} READY]</color>"
                : $"<color=#FF5A6A>[{key}: S{skillNumber} LOCKED]</color>";
        }

        private void HandleSkillFeedback(string message)
        {
            EnsureSkillStatusUI();
            if (skillEventText == null)
            {
                return;
            }

            skillEventText.text = message;
            skillEventText.gameObject.SetActive(true);
            skillEventHideTime = Time.unscaledTime + 2.5f;
            RefreshSkillStatusUI();
        }
        
        public void ShowEndingSequence(InnerCharacterController winner)
        {
            HideAllPanels();
            
            if (endingPanel != null)
            {
                endingPanel.SetActive(true);
                
                if (endingText != null)
                {
                    endingText.text = "HARMONY ACHIEVED";
                }
                
                if (harmonyText != null)
                {
                    string randomQuote = harmonyQuotes[Random.Range(0, harmonyQuotes.Length)];
                    harmonyText.text = randomQuote;
                    
                    // Show quote after a delay
                    Invoke(nameof(ShowHarmonyQuote), 2f);
                }
            }
            
            // Play screen fade effect
            if (screenFadeAnimator != null)
            {
                screenFadeAnimator.SetTrigger("FadeToBlack");
            }
            
            // Play harmony particles
            if (harmonyParticles != null)
            {
                harmonyParticles.Play();
            }
        }
        
        private void ShowHarmonyQuote()
        {
            if (harmonyText != null)
            {
                // Fade in the harmony quote
                CanvasGroup canvasGroup = harmonyText.GetComponent<CanvasGroup>();
                if (canvasGroup == null)
                {
                    canvasGroup = harmonyText.gameObject.AddComponent<CanvasGroup>();
                }
                
                StartCoroutine(FadeText(canvasGroup, 0f, 1f, 1f));
            }
        }
        
        private System.Collections.IEnumerator TypewriterEffect(TextMeshProUGUI textComponent, string text)
        {
            textComponent.text = "";
            
            foreach (char c in text)
            {
                textComponent.text += c;
                yield return new WaitForSeconds(0.05f);
            }
        }
        
        private System.Collections.IEnumerator FadeText(CanvasGroup canvasGroup, float startAlpha, float endAlpha, float duration)
        {
            float elapsedTime = 0f;
            
            while (elapsedTime < duration)
            {
                canvasGroup.alpha = Mathf.Lerp(startAlpha, endAlpha, elapsedTime / duration);
                elapsedTime += Time.deltaTime;
                yield return null;
            }
            
            canvasGroup.alpha = endAlpha;
        }
        
        public void ShowPauseMenu()
        {
            // Implementation for pause menu
        }
        
        public void HidePauseMenu()
        {
            // Implementation for hiding pause menu
        }
    }
}
