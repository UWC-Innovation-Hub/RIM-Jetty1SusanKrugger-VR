using Oculus.Interaction;
using Oculus.Interaction.HandGrab;
using Oculus.Interaction.Input;
using UnityEngine;
using UnityEngine.UI;

[DisallowMultipleComponent]
public class CellHoldSelector : MonoBehaviour
{
    [Header("Dependencies")]
    [SerializeField] private PrisonerSortModule prisonerSortModule;
    [SerializeField] private InteractableUnityEventWrapper cellInteractable;
    [SerializeField] private DistanceHandGrabInteractable cellDistanceInteractable;
    [SerializeField] private GameObject cellRouteObject;
    [SerializeField] private Material cellRouteMaterial;

    [Header("Interaction")]
    [Min(0.1f)]
    [SerializeField] private float holdDuration = 3f;

    [Header("Indicator")]
    [SerializeField] private Sprite progressSprite;
    [SerializeField] private Vector2 indicatorSize = new Vector2(100f, 100f);
    [SerializeField] private Vector3 indicatorScale = new Vector3(0.0004f, 0.0004f, 0.0004f);
    [SerializeField] private Transform leftHandAnchorOverride;
    [SerializeField] private Vector3 leftHandLocalOffset = new Vector3(0f, 0.08f, 0.02f);
    [SerializeField] private Vector3 leftHandLocalEulerAngles = new Vector3(-60f, 180f, 0f);
    [SerializeField] private Transform rightHandAnchorOverride;
    [SerializeField] private Vector3 rightHandLocalOffset = new Vector3(0f, 0.08f, 0.02f);
    [SerializeField] private Vector3 rightHandLocalEulerAngles = new Vector3(-60f, 180f, 0f);
    [SerializeField] private Color backgroundColor = new Color(0.8962264f, 0.8962264f, 0.8962264f, 0.2f);
    [SerializeField] private Color fillColor = new Color(1f, 0.925f, 0.6f, 1f);
    [SerializeField] private Color selectedFillColor = new Color(1f, 0.45f, 0.35f, 1f);

    [Header("Cell Highlight")]
    [SerializeField] private Color idleEmissionColor = new Color(1f, 0.8509f, 0.2980f);
    [SerializeField] private float inactiveEmissionStrength = 0f;
    [SerializeField] private float idleEmissionStrength = 0f;
    [SerializeField] private float hoverEmissionStrength = 0f;
    [SerializeField] private Color selectedEmissionColor = new Color(0.3537736f, 0.49710897f, 1f, 1f);
    [SerializeField] private float selectedEmissionStrength = 0f;

    private sealed class HandProgress
    {
        public float Elapsed;
        public Transform Anchor;
        public RectTransform IndicatorRoot;
        public CanvasGroup CanvasGroup;
        public Image FillArc;
    }

    private readonly HandProgress _left = new HandProgress();
    private readonly HandProgress _right = new HandProgress();
    private bool _interactionEnabled;
    private bool _selectionLocked;

    public bool IsSelectionCommitted => _selectionLocked;

    private void Reset()
    {
        ResolveDependencies();
    }

    private void Awake()
    {
        Initialize();
    }

    private void OnEnable()
    {
        Initialize();
    }

    private void OnDisable()
    {
        ResetHolds();
    }

    private void OnDestroy()
    {
        ResetHolds();
    }

    private void LateUpdate()
    {
        if (!_interactionEnabled || _selectionLocked)
            return;

        bool leftHovering = false;
        bool rightHovering = false;
        if (cellDistanceInteractable != null && cellDistanceInteractable.isActiveAndEnabled &&
            cellInteractable != null && cellInteractable.isActiveAndEnabled)
        {
            // The wrapper's aggregate hover events do not identify the hand, and do
            // not fire again when a second hand joins an already-hovered target.
            foreach (IInteractorView view in cellDistanceInteractable.InteractorViews)
            {
                if (!(view is DistanceHandGrabInteractor interactor) || !interactor.isActiveAndEnabled ||
                    (interactor.State != InteractorState.Hover && interactor.State != InteractorState.Select))
                    continue;

                IHand hand = interactor.Hand;
                if (hand == null || !hand.IsConnected || !hand.IsTrackedDataValid)
                    continue;

                if (hand.Handedness == Handedness.Left)
                    leftHovering = true;
                else if (hand.Handedness == Handedness.Right)
                    rightHovering = true;
            }
        }

        UpdateHolds(leftHovering, rightHovering, Time.deltaTime);
    }

    private void UpdateHolds(bool leftHovering, bool rightHovering, float deltaTime)
    {
        if (!_interactionEnabled || _selectionLocked)
            return;

        bool completed = AdvanceHold(_left, Handedness.Left, leftHovering, deltaTime);
        completed |= AdvanceHold(_right, Handedness.Right, rightHovering, deltaTime);
        if (completed)
        {
            CommitSelection();
            return;
        }

        ApplyCellMaterial(leftHovering || rightHovering ? hoverEmissionStrength : ResolveIdleEmissionStrength(), idleEmissionColor);
    }

    private bool AdvanceHold(HandProgress progress, Handedness handedness, bool hovering, float deltaTime)
    {
        if (!hovering)
        {
            progress.Elapsed = 0f;
            HideIndicator(progress);
            return false;
        }

        progress.Elapsed += Mathf.Max(0f, deltaTime);
        float normalized = Mathf.Clamp01(progress.Elapsed / Mathf.Max(0.1f, holdDuration));
        ShowIndicator(progress, handedness, normalized, normalized >= 1f ? selectedFillColor : fillColor);
        return normalized >= 1f;
    }

    private void ResetHolds()
    {
        _left.Elapsed = 0f;
        _right.Elapsed = 0f;
        HideIndicator(_left);
        HideIndicator(_right);
    }

    public void Bind(PrisonerSortModule module)
    {
        prisonerSortModule = module;
    }

    public void ResetSelectionState()
    {
        ResolveDependencies();
        _interactionEnabled = true;
        _selectionLocked = false;
        ResetHolds();
        ApplyCellMaterial(ResolveIdleEmissionStrength(), idleEmissionColor);
        SetWrapperEnabled(true);
    }

    public void SetInteractionEnabled(bool enabled)
    {
        _interactionEnabled = enabled;

        if (!enabled)
        {
            ResetHolds();

            if (!_selectionLocked)
                ApplyCellMaterial(inactiveEmissionStrength, idleEmissionColor);
        }

        SetWrapperEnabled(enabled);
    }

    public void SelectCellNow()
    {
        if (!_interactionEnabled || _selectionLocked)
            return;

        CommitSelection();
    }

    private void Initialize()
    {
        ResolveDependencies();
        EnsureHandIndicator(_left, Handedness.Left);
        EnsureHandIndicator(_right, Handedness.Right);
        ApplyCellMaterial(ResolveIdleEmissionStrength(), idleEmissionColor);
        ResetHolds();
    }

    private void ResolveDependencies()
    {
        if (prisonerSortModule == null)
            prisonerSortModule = GetComponentInParent<PrisonerSortModule>();

        if (prisonerSortModule == null)
            prisonerSortModule = FindFirstObjectByType<PrisonerSortModule>();

        if (cellInteractable == null)
            cellInteractable = GetComponentInChildren<InteractableUnityEventWrapper>(true);

        if (cellRouteObject == null && cellInteractable != null)
            cellRouteObject = cellInteractable.gameObject;

        if (cellDistanceInteractable == null && cellInteractable != null)
            cellDistanceInteractable = cellInteractable.GetComponent<DistanceHandGrabInteractable>();
    }

    private void CommitSelection()
    {
        if (!_interactionEnabled || _selectionLocked)
            return;

        _selectionLocked = true;
        _interactionEnabled = false;

        ApplyCellMaterial(selectedEmissionStrength, selectedEmissionColor);
        ResetHolds();
        SetWrapperEnabled(false);
        // Completion can synchronously deactivate the module and resume Timeline.
        // Finish local feedback cleanup before notifying it.
        prisonerSortModule?.SelectCell();
    }

    private void SetWrapperEnabled(bool enabled)
    {
        if (cellInteractable != null)
            cellInteractable.enabled = enabled;
    }

    private void ApplyCellMaterial(float emissionStrength, Color emissionColor)
    {
        if (cellRouteMaterial == null)
            return;

        cellRouteMaterial.SetColor("_EmissionColor", emissionColor);
        cellRouteMaterial.SetFloat("_EmissionStrength", emissionStrength);
    }

    private float ResolveIdleEmissionStrength()
    {
        bool moduleActive = prisonerSortModule != null && prisonerSortModule.IsActive;
        return moduleActive ? idleEmissionStrength : inactiveEmissionStrength;
    }

    private void EnsureHandIndicator(HandProgress progress, Handedness handedness)
    {
        if (progressSprite == null)
            return;

        if (progress.Anchor == null)
            progress.Anchor = ResolveHandAnchor(handedness);
        if (progress.Anchor == null)
            return;

        if (progress.IndicatorRoot == null)
        {
            string indicatorName = handedness == Handedness.Left ? "LeftHandCellHoldIndicator" : "RightHandCellHoldIndicator";
            Transform existing = progress.Anchor.Find(indicatorName);
            if (existing == null)
                existing = CreateIndicatorRoot(progress.Anchor, progress.Anchor.gameObject.layer, indicatorName).transform;

            progress.IndicatorRoot = existing as RectTransform;
            progress.CanvasGroup = existing.GetComponent<CanvasGroup>();
            progress.FillArc = existing.Find("FillArc")?.GetComponent<Image>();
        }

        if (progress.IndicatorRoot == null)
            return;

        if (progress.IndicatorRoot.parent != progress.Anchor)
            progress.IndicatorRoot.SetParent(progress.Anchor, false);

        progress.IndicatorRoot.localPosition = handedness == Handedness.Left ? leftHandLocalOffset : rightHandLocalOffset;
        progress.IndicatorRoot.localRotation = Quaternion.Euler(handedness == Handedness.Left ? leftHandLocalEulerAngles : rightHandLocalEulerAngles);
        progress.IndicatorRoot.localScale = indicatorScale;

        if (progress.FillArc != null)
        {
            progress.FillArc.sprite = progressSprite;
            progress.FillArc.type = Image.Type.Filled;
            progress.FillArc.fillMethod = Image.FillMethod.Radial360;
            progress.FillArc.fillOrigin = 0;
            progress.FillArc.fillClockwise = true;
            progress.FillArc.raycastTarget = false;
        }
    }

    private GameObject CreateIndicatorRoot(Transform parent, int layer, string indicatorName)
    {
        GameObject indicatorRoot = new GameObject(indicatorName, typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(CanvasGroup));
        indicatorRoot.layer = layer;
        indicatorRoot.transform.SetParent(parent, false);

        RectTransform rootRect = indicatorRoot.GetComponent<RectTransform>();
        rootRect.sizeDelta = indicatorSize;
        rootRect.localScale = indicatorScale;
        rootRect.localPosition = Vector3.zero;
        rootRect.localRotation = Quaternion.identity;

        Canvas canvas = indicatorRoot.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;

        CanvasScaler scaler = indicatorRoot.GetComponent<CanvasScaler>();
        scaler.dynamicPixelsPerUnit = 1f;
        scaler.referencePixelsPerUnit = 100f;

        CreateImageChild(indicatorRoot.transform, "BackgroundArc", backgroundColor, false);
        CreateImageChild(indicatorRoot.transform, "FillArc", fillColor, true);

        return indicatorRoot;
    }

    private void CreateImageChild(Transform parent, string childName, Color color, bool filled)
    {
        GameObject imageObject = new GameObject(childName, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        imageObject.layer = parent.gameObject.layer;
        imageObject.transform.SetParent(parent, false);

        RectTransform rect = imageObject.GetComponent<RectTransform>();
        rect.sizeDelta = indicatorSize;
        rect.localPosition = Vector3.zero;
        rect.localRotation = Quaternion.identity;
        rect.localScale = Vector3.one;

        Image image = imageObject.GetComponent<Image>();
        image.color = color;
        image.sprite = progressSprite;
        image.raycastTarget = false;

        if (!filled)
            return;

        image.type = Image.Type.Filled;
        image.fillMethod = Image.FillMethod.Radial360;
        image.fillOrigin = 0;
        image.fillClockwise = true;
        image.fillAmount = 0f;
    }

    private Transform ResolveHandAnchor(Handedness handedness)
    {
        Transform anchorOverride = handedness == Handedness.Left ? leftHandAnchorOverride : rightHandAnchorOverride;
        if (anchorOverride != null)
            return anchorOverride;

        string side = handedness == Handedness.Left ? "Left" : "Right";
        Transform anchor = FindTransformByName(side + "HandAnchor");
        if (anchor != null)
            return anchor;

        return FindTransformByName(side + "ControllerInHandAnchor");
    }

    private Transform FindTransformByName(string targetName)
    {
        Transform[] transforms = FindObjectsByType<Transform>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < transforms.Length; i++)
        {
            if (transforms[i].name == targetName)
                return transforms[i];
        }

        return null;
    }

    private void ShowIndicator(HandProgress progress, Handedness handedness, float fillAmount, Color fillArcColor)
    {
        EnsureHandIndicator(progress, handedness);

        if (progress.FillArc == null)
            return;

        SetIndicatorVisible(progress, true);
        progress.FillArc.color = fillArcColor;
        progress.FillArc.fillAmount = Mathf.Clamp01(fillAmount);
    }

    private void HideIndicator(HandProgress progress)
    {
        if (progress.FillArc != null)
        {
            progress.FillArc.fillAmount = 0f;
            progress.FillArc.color = fillColor;
        }

        SetIndicatorVisible(progress, false);
    }

    private void SetIndicatorVisible(HandProgress progress, bool visible)
    {
        if (progress.CanvasGroup == null)
            return;

        progress.CanvasGroup.alpha = visible ? 1f : 0f;
        progress.CanvasGroup.interactable = false;
        progress.CanvasGroup.blocksRaycasts = false;
    }
}
