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
    [Tooltip("Fired when the character starts their opening line.")]
    [SerializeField] private string talkingTrigger = "StartTalking";
    [Tooltip("Fired when the opening line ends and the character waits for the player to respond.")]
    [SerializeField] private string waitingTrigger = "WaitingForResponse";
    [Tooltip("Fired when the player picks the response and the character replies.")]
    [SerializeField] private string respondedTrigger = "PlayerResponded";
    [Tooltip("Fired when the response timer runs out and the character gives the fallback reply.")]
    [SerializeField] private string noResponseTrigger = "NoResponse";
    [Tooltip("Fired when the character returns to idle (end of reply, or when deactivated).")]
    [SerializeField] private string idleTrigger = "StopTalking";

    [Header("Facial Animation")]
    [Tooltip("Name of the Override layer on the body Animator that holds the face states.")]
    [SerializeField] private string faceLayerName = "Face";
    [Tooltip("How long the face layer takes to blend in and out. 0 snaps instantly.")]
    [SerializeField] private float faceBlendDuration = 0.15f;
    [Tooltip("Face-layer trigger fired when the character starts the opening line. Must differ from the body triggers.")]
    [SerializeField] private string faceTalkingTrigger = "FaceTalking";
    [Tooltip("Face-layer trigger fired when the character replies, whether the player responded or the timer ran out.")]
    [SerializeField] private string faceRespondedTrigger = "FaceResponding";

    public string CharacterName => characterName;

    private Coroutine _dialogueRoutine;
    private Coroutine _faceBlendRoutine;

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
            audioSource.clip = null;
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
    }

    public void ResumeAnimation()
    {
        if (bodyAnimator != null)
        {
            bodyAnimator.speed = 1f;
        }
    }

    //ANIMATION HELPERS

    private enum AnimState
    {
        None = -1,
        Talking = 0,
        Waiting = 1,
        Responded = 2,
        NoResponse = 3,
        Idle = 4
    }

    private void SetAnimState(AnimState state)
    {
        if (state == AnimState.None)
        {
            return;
        }

        int index = (int)state;

        FireStateTrigger(bodyAnimator, new[] { talkingTrigger, waitingTrigger, respondedTrigger, noResponseTrigger, idleTrigger }, index);

        // The face only has two states: the opening line and the reply.
        // Waiting and Idle are left empty, so nothing fires on the face for them.
        string faceReply = string.IsNullOrEmpty(faceRespondedTrigger) ? faceTalkingTrigger : faceRespondedTrigger;

        FireStateTrigger(bodyAnimator, new[] { faceTalkingTrigger, "", faceReply, faceReply, "" }, index);

        // The face layer is only active while the character is speaking, so the body's
        // face-tracking data plays the rest of the time
        bool speaking = state == AnimState.Talking || state == AnimState.Responded || state == AnimState.NoResponse;
        SetFaceLayerWeight(speaking ? 1f : 0f);
    }

    private static void FireStateTrigger(Animator animator, string[] triggers, int index)
    {
        if (animator == null)
        {
            return;
        }

        // Clear every conversation trigger first so a stale one can't fire a transition
        // the moment the next state begins. Only one trigger is ever pending at a time.
        for (int i = 0; i < triggers.Length; i++)
        {
            if (!string.IsNullOrEmpty(triggers[i]))
            {
                animator.ResetTrigger(triggers[i]);
            }
        }

        if (!string.IsNullOrEmpty(triggers[index]))
        {
            animator.SetTrigger(triggers[index]);
        }
    }

    private void SetFaceLayerWeight(float target)
    {
        if (bodyAnimator == null)
        {
            return;
        }

        int layer = bodyAnimator.GetLayerIndex(faceLayerName);

        if (layer < 0)
        {
            Debug.LogWarning($"[CharacterConversation] '{characterName}': no layer named '{faceLayerName}' on the body Animator.");
            return;
        }

        if (_faceBlendRoutine != null)
        {
            StopCoroutine(_faceBlendRoutine);
            _faceBlendRoutine = null;
        }

        if (faceBlendDuration <= 0f || !isActiveAndEnabled)
        {
            bodyAnimator.SetLayerWeight(layer, target);
            return;
        }

        _faceBlendRoutine = StartCoroutine(BlendFaceLayer(layer, target));
    }

    private IEnumerator BlendFaceLayer(int layer, float target)
    {
        float start = bodyAnimator.GetLayerWeight(layer);
        float elapsed = 0f;

        while (elapsed < faceBlendDuration)
        {
            elapsed += Time.deltaTime;
            bodyAnimator.SetLayerWeight(layer, Mathf.Lerp(start, target, elapsed / faceBlendDuration));
            yield return null;
        }

        bodyAnimator.SetLayerWeight(layer, target);
        _faceBlendRoutine = null;
    }

    private void SetIdle()
    {
        SetAnimState(AnimState.Idle);
    }

    //DIALOGUE FLOW

    private IEnumerator PlayClipAndWait(AudioClip clip, AnimState startState, AnimState endState)
    {
        if (audioSource == null || clip == null)
        {
            yield break;
        }

        Debug.Log($"[CharacterConversation] '{characterName}' starting clip '{clip.name}' (length: {clip.length:0.00}s).");

        SetAnimState(startState);

        audioSource.clip = clip;
        audioSource.Play();

        yield return new WaitForSeconds(clip.length);

        // Clear the clip so a Play On Awake source can never replay a stale line
        audioSource.Stop();
        audioSource.clip = null;

        SetAnimState(endState);
    }

    private IEnumerator ResponseTimeoutRoutine(System.Action<int> onTimeout)
    {
        yield return new WaitForSeconds(responseTimeout);
        Debug.Log($"[CharacterConversation] '{characterName}' response timed out. Auto-selecting fallback (index 1).");
        onTimeout(Mathf.Min(1, dialogueData.choices.Length - 1));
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
            yield return PlayClipAndWait(dialogueData.openingClip, AnimState.Talking, AnimState.None);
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

        SetAnimState(AnimState.Waiting);

        Coroutine timeoutRoutine = null;
        if (responseTimeout > 0f)
        {
            timeoutRoutine = StartCoroutine(ResponseTimeoutRoutine(i =>
            {
                timedOut = true;
                selectedIndex = i;
            }));
        }


        yield return new WaitUntil(() => selectedIndex >= 0);

        if (timeoutRoutine != null)
        {
            StopCoroutine(timeoutRoutine);
        }

        dialogueUI.OnChoiceSelected -= OnChoice;
        dialogueUI.Hide();

        DialogueChoice chosen = dialogueData.choices[selectedIndex];
        AnimState replyState = timedOut ? AnimState.NoResponse : AnimState.Responded;

        if (chosen.replyClip != null && audioSource != null)
        {
            yield return PlayClipAndWait(chosen.replyClip, replyState, AnimState.Idle);
        }
        else
        {
            // No reply line to play, so don't leave the character stuck in the waiting state
            SetIdle();
        }

        _dialogueRoutine = null;
        FinishConversation();
    }
}