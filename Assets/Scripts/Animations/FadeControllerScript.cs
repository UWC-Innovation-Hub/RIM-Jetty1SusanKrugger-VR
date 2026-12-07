using System.Collections;
using UnityEngine;

public class FadeController : MonoBehaviour
{
    [SerializeField] private Renderer fadeRenderer;
    [SerializeField] private float defaultFadeDuration = 0.5f;
    [SerializeField] private bool logFadeTransitions = false;

    public bool ShouldFadeOnStart;

    private Material _mat;
    private MaterialPropertyBlock _rendererProperties;
    private MaterialPropertyBlock _materialProperties;
    private int _colorPropertyId;
    private int _fadeRequestId;

    public float CurrentAlpha => _mat != null ? GetVisibleColor().a : 1f;

    private void Awake()
    {
        if (!fadeRenderer)
            fadeRenderer = GetComponent<Renderer>();

        if (!fadeRenderer)
        {
            Debug.LogWarning($"{name}: FadeController requires a Renderer.");
            enabled = false;
            return;
        }

        _mat = fadeRenderer.material;
        _colorPropertyId = Shader.PropertyToID(_mat.HasProperty("_BaseColor") ? "_BaseColor" : "_Color");
        _rendererProperties = new MaterialPropertyBlock();
        _materialProperties = new MaterialPropertyBlock();
        SetAlpha(1f);
    }

    private void Start()
    {
        if(ShouldFadeOnStart)
        {
            FadeIn();
        }
    }

    public void FadeIn(float duration = -1f)   // Fade from black to clear
    {
        StartCoroutine(FadeInRoutine(duration));
    }

    public void FadeOut(float duration = -1f)  // Fade to black
    {
        StartCoroutine(FadeOutRoutine(duration));
    }

    public IEnumerator FadeInRoutine(float duration = -1f)
    {
        yield return FadeRoutine(0f, duration);
    }

    public IEnumerator FadeOutRoutine(float duration = -1f)
    {
        yield return FadeRoutine(1f, duration);
    }

    public void SetBlackInstant()
    {
        SetAlphaInstant(1f);
    }

    public void SetClearInstant()
    {
        SetAlphaInstant(0f);
    }

    public void SetAlphaInstant(float alpha)
    {
        _fadeRequestId++;
        SetAlpha(Mathf.Clamp01(alpha));
    }

    private IEnumerator FadeRoutine(float target, float duration)
    {
        if (duration < 0f)
            duration = defaultFadeDuration;

        float start = CurrentAlpha;

        if (logFadeTransitions)
            Debug.Log($"{name}: Fade alpha {start:0.###} -> {target:0.###} over {Mathf.Max(0f, duration):0.###}s.", this);

        // duration == 0 => instant
        if (duration <= 0f)
        {
            _fadeRequestId++;
            SetAlpha(target);
            yield break;
        }

        int requestId = ++_fadeRequestId;
        float time = 0f;


        while (time < duration)
        {

            if (requestId != _fadeRequestId)
                yield break;

            time += Time.deltaTime;
            float alpha = Mathf.Lerp(start, target, time / duration);
            SetAlpha(alpha);
            yield return null;
        }

        if (requestId == _fadeRequestId)
            SetAlpha(target);
    }

    private void SetAlpha(float alpha)
    {
        Color c = GetVisibleColor();
        c.a = alpha;
        _mat.SetColor(_colorPropertyId, c);

        // Timeline animates renderer material properties through a property block.
        // Updating only the material leaves that visible override unchanged. Keep
        // other overrides intact and let Timeline write this same property on resume.
        if (_rendererProperties.HasColor(_colorPropertyId))
        {
            _rendererProperties.SetColor(_colorPropertyId, c);
            fadeRenderer.SetPropertyBlock(_rendererProperties);
        }

        if (_materialProperties.HasColor(_colorPropertyId))
        {
            _materialProperties.SetColor(_colorPropertyId, c);
            fadeRenderer.SetPropertyBlock(_materialProperties, 0);
        }
    }

    private Color GetVisibleColor()
    {
        fadeRenderer.GetPropertyBlock(_rendererProperties);
        fadeRenderer.GetPropertyBlock(_materialProperties, 0);

        // A per-material block takes precedence over a renderer-wide block.
        if (!_materialProperties.isEmpty)
            return _materialProperties.HasColor(_colorPropertyId)
                ? _materialProperties.GetColor(_colorPropertyId)
                : _mat.GetColor(_colorPropertyId);

        return _rendererProperties.HasColor(_colorPropertyId)
            ? _rendererProperties.GetColor(_colorPropertyId)
            : _mat.GetColor(_colorPropertyId);
    }
}
