using System.Collections;
using UnityEngine;
using UnityEngine.Events;

public class CharacterConversation : InteractionModuleBase
{
    [Header("Character Info")]
    [SerializeField] private string characterName = "Character";

    [Header("Dialogue")]
    [SerializeField] private DialogueData dialogueData;
    [SerializeField] private AudioSource audioSource;
    [SerializeField] private DialogueUI dialogueUI;
    [SerializeField] private float startDelay = 0.5f;
    [SerializeField] private float responseTimeout = 10f;

    [Header("Spotlight")]
    [SerializeField] private CharacterSpotlight spotlight;

    [Header("Highlight")]
    [SerializeField] private CharacterHighlight highlight;

    [Header("Conversation Complete Event")]
    [SerializeField] private UnityEvent onConversationEnded;

    [Header("Animation")]
    [SerializeField] private Animator bodyAnimator;
    [SerializeField] private string talkingTrigger = "StartTalking";
    [SerializeField] private string waitingTrigger = "WaitingForResponse";
    [SerializeField] private string respondedTrigger = "PlayerResponded";
    [SerializeField] private string noResponseTrigger = "NoResponse";
    [SerializeField] private string idleTrigger = "StopTalking";

    [Header("Facial Animation")]
    [SerializeField] private Animator facialAnimator;
    [SerializeField] private string faceTalkingTrigger = "StartTalking";

    public string CharacterName => characterName;

    private Coroutine _dialogueRoutine;

    //INTERACTIONMODULEBASE OVERRIDES

    public override void Activate()
    {
        Debug.Log($"[CharacterConversation] Activate() called on '{characterName}'. highlight assigned: {highlight != null}");

        base.Activate();

        if (spotlight != null)
        {
            spotlight.Activate();
        }

        if (highlight != null)
        {
            Debug.Log($"[CharacterConversation] Calling highlight.Hide() on '{characterName}'.");
            highlight.Hide();
        }
        else
        {
            Debug.LogWarning($"[CharacterConversation] '{characterName}' has no highlight assigned � cannot fade it out.");
        }

        if (_dialogueRoutine != null)
        {
            StopCoroutine(_dialogueRoutine);
        }

        _dialogueRoutine = StartCoroutine(DialogueRoutine());
    }

    public override void Deactivate()
    {
        if (_dialogueRoutine != null)
        {
            StopCoroutine(_dialogueRoutine);
            _dialogueRoutine = null;
        }

        if (spotlight != null)
        {
            spotlight.Deactivate();
        }

        if (dialogueUI != null)
        {
            dialogueUI.Hide();
        }

        if (audioSource != null)
        {
            audioSource.Stop();
        }

        SetIdle();

        base.Deactivate();
    }

    //PUBLIC API

    public void FinishConversation()
    {
        if (!IsActive || IsComplete)
        {
            return;
        }
        onConversationEnded?.Invoke();
        Complete();
    }

    public void ShowHighlight()
    {
        if (highlight != null)
        {
            highlight.Show();
        }
    }

    public void HideHighlight()
    {
        if (highlight != null)
        {
            highlight.Hide();
        }
    }

    public void PauseAnimation()
    {
        if (bodyAnimator != null)
        {
            bodyAnimator.speed = 0f;
        }

        if (facialAnimator != null)
        {
            facialAnimator.speed = 0f;
        }
    }

    public void ResumeAnimation()
    {
        if (bodyAnimator != null)
        {
            bodyAnimator.speed = 1f;
        }

        if (facialAnimator != null)
        {
            facialAnimator.speed = 1f;
        }
    }

    //ANIMATION HELPERS

    private void SetBodyTrigger(string trigger)
    {
        if (bodyAnimator == null || string.IsNullOrEmpty(trigger))
        {
            return;
        }

        bodyAnimator.ResetTrigger(talkingTrigger);
        bodyAnimator.ResetTrigger(waitingTrigger);
        bodyAnimator.ResetTrigger(respondedTrigger);
        bodyAnimator.ResetTrigger(noResponseTrigger);
        bodyAnimator.ResetTrigger(idleTrigger);

        bodyAnimator.SetTrigger(trigger);
    }

    private void SetFaceTalking()
    {
        if (facialAnimator != null)
        {
            facialAnimator.SetTrigger(faceTalkingTrigger);
        }
    }

    private void SetIdle()
    {
        SetBodyTrigger(idleTrigger);
    }

    //DIALOGUE FLOW

    private IEnumerator PlayClipAndWait(AudioClip clip, string startTrigger, string endTrigger)
    {
        if (audioSource == null || clip == null)
        {
            yield break;
        }

        Debug.Log($"[CharacterConversation] '{characterName}' starting clip '{clip.name}' (length: {clip.length:0.00}s).");

        SetBodyTrigger(startTrigger);
        SetFaceTalking();

        audioSource.clip = clip;
        audioSource.Play();

        yield return new WaitForSeconds(clip.length);

        audioSource.Stop();
        audioSource.clip = null;

        SetBodyTrigger(endTrigger);
    }

    private IEnumerator ResponseTimeoutRoutine(System.Action<int> onTimeout)
    {
        yield return new WaitForSeconds(responseTimeout);
        Debug.Log($"[CharacterConversation] '{characterName}' response timed out. Auto-selecting fallback (index 1).");
        onTimeout(1);
    }

    private IEnumerator DialogueRoutine()
    {
        if (dialogueData == null)
        {
            FinishConversation();
            yield break;
        }

        if (startDelay > 0)
        {
            yield return new WaitForSeconds(startDelay);
        }

        if (dialogueData.openingClip != null && audioSource != null)
        {
            yield return PlayClipAndWait(dialogueData.openingClip, talkingTrigger, null);
        }
        else
        {
            if (dialogueData.openingClip == null)
            {
                Debug.LogWarning($"[CharacterConversation] '{characterName}' has no opening clip assigned.");
            }

            if (audioSource == null)
            {
                Debug.LogWarning($"[CharacterConversation] '{characterName}' has no AudioSource assigned.");
            }
        }

        if (dialogueData.choices == null || dialogueData.choices.Length == 0)
        {
            Debug.LogWarning($"[CharacterConversation] '{characterName}' DialogueData has no choices.");
            FinishConversation();
            yield break;
        }

        int selectedIndex = -1;
        bool timedOut = false;

        void OnChoice(int index) => selectedIndex = index;
        dialogueUI.OnChoiceSelected += OnChoice;
        dialogueUI.Show(dialogueData.choices);

        SetBodyTrigger(waitingTrigger);

        Coroutine timeoutRoutine = null;
        if (responseTimeout > 0f)
        {
            timeoutRoutine = StartCoroutine(ResponseTimeoutRoutine(i => { timedOut = true; selectedIndex = i; }));
        }


        yield return new WaitUntil(() => selectedIndex >= 0);

        if (timeoutRoutine != null)
        {
            StopCoroutine(timeoutRoutine);
        }

        dialogueUI.OnChoiceSelected -= OnChoice;
        dialogueUI.Hide();

        DialogueChoice chosen = dialogueData.choices[selectedIndex];
        string replyTrigger = timedOut ? noResponseTrigger : respondedTrigger;

        if (chosen.replyClip != null && audioSource != null)
        {
            yield return PlayClipAndWait(chosen.replyClip, replyTrigger, idleTrigger);
        }
        else
        {
            SetIdle();
        }

        _dialogueRoutine = null;
        FinishConversation();
    }
}