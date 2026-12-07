using UnityEngine;

/// <summary>
/// Pauses the sequence for cell selection. Timeline owns all prisoner movement.
/// </summary>
public class PrisonerSortModule : InteractionModuleBase
{
    [Header("Cell Selection")]
    [SerializeField] private CellHoldSelector cellInteractable;
    [SerializeField] private AudioSource selectionAudio;

    private void Reset()
    {
        ResolveDependencies();
    }

    protected override void Awake()
    {
        base.Awake();
        ResolveDependencies();

        if (cellInteractable != null)
        {
            cellInteractable.Bind(this);
            cellInteractable.SetInteractionEnabled(false);
        }
    }

    public override void Activate()
    {
        base.Activate();
        ResolveDependencies();

        if (cellInteractable != null)
        {
            cellInteractable.Bind(this);
            cellInteractable.ResetSelectionState();
            cellInteractable.SetInteractionEnabled(true);
        }
    }

    public override void Deactivate()
    {
        if (cellInteractable != null)
            cellInteractable.SetInteractionEnabled(false);

        base.Deactivate();
    }

    public void SelectCell()
    {
        if (!IsActive || IsComplete)
            return;

        if (cellInteractable != null)
            cellInteractable.SetInteractionEnabled(false);

        if (selectionAudio != null)
            selectionAudio.Play();

        Complete();
    }

    // Retained for existing UnityEvents. Selection no longer dispatches prisoners.
    public void SendBatchToCell()
    {
        SelectCell();
    }

    // Older scripts and animation events may still report arrivals. Only cell
    // selection or the timeout may complete this interaction now.
    public void RegisterParticipantArrived(string participantId) { }
    public void RegisterPrisonerArrived() { }
    public void RegisterParticipantFinished(string participantId) { }

    protected override void OnInteractionTimedOut()
    {
        Debug.Log($"[{name}] Prisoner sort timed out. Selecting the cell and resuming the sequence.");
        SelectCell();
    }

    private void ResolveDependencies()
    {
        if (cellInteractable == null)
            cellInteractable = GetComponentInChildren<CellHoldSelector>(true);

        if (cellInteractable == null)
            cellInteractable = FindFirstObjectByType<CellHoldSelector>();

        if (selectionAudio == null)
            selectionAudio = GetComponentInChildren<AudioSource>(true);
    }
}
