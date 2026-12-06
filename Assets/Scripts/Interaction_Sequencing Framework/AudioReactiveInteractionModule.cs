using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.Serialization;

/// A listening sequence controlled either by SequenceBrain signals or by the
/// GameObject's activation window (for example, a Timeline Activation Track).
public class AudioReactiveInteractionModule : InteractionModuleBase
{
    public enum ActivationMode
    {
        SignalControlled = 0,
        GameObjectControlled = 1
    }

    public enum PlaybackMode
    {
        UseAudioSourceSetting,
        PlayOnce,
        LoopForDuration
    }

    [System.Serializable]
    public sealed class AudioStep
    {
        public string label;
        public AudioSource audioSource;
        [Tooltip("The peak detector for this source. The module connects it to the shared wave controller.")]
        public AcousticAudioTrigger audioTrigger;
        [Tooltip("Optional wave origin. When unassigned, waves originate at this AudioSource's transform.")]
        public Transform waveOrigin;
        [Tooltip("Optional legacy Animation to synchronize with this sound (for example, the flight on the AudioSource parent). The module disables automatic playback, restarts its default clip from zero with the sound, and stops it when the sound ends. Leave empty to keep existing animation behaviour.")]
        public Animation playbackAnimation;
        [Tooltip("Use AudioSource Setting respects its Loop checkbox. Play Once plays the clip to its end. Loop For Duration explicitly loops it.")]
        public PlaybackMode playbackMode = PlaybackMode.UseAudioSourceSetting;
        [Tooltip("Maximum playback time when looping, including when the AudioSource's Loop checkbox is used. Ignored for non-looping clips.")]
        [Min(0.1f)] public float loopDuration = 20f;
    }

    [Header("Activation")]
    [Tooltip("Signal Controlled uses SequenceBrain transitions. GameObject Controlled starts on enable in Play Mode and cleans up on disable; it ignores the interaction timeout and leaves the main Timeline running. Start the GameObject inactive when using an Activation Track. Set this before entering Play Mode.")]
    [SerializeField] private ActivationMode activationMode = ActivationMode.SignalControlled;

    [Header("Sound and reveal")]
    [SerializeField] private GameObject revealRoot;
    [Tooltip("Played in list order, one source at a time. All reveal objects can share the Audio_Exterior layer.")]
    [SerializeField] private List<AudioStep> audioSteps = new List<AudioStep>();
    [Tooltip("Silence between one source stopping and the next starting. Previous waves decay during this gap and are cleared before moving the origin.")]
    [SerializeField, Min(0f)] private float intervalBetweenSources = 2f;
    [Tooltip("One shared controller for the sequential sources. Do not add competing controllers for the same reveal material.")]
    [SerializeField] private AcousticWaveController waveController;
    [Tooltip("Delay before the first sound in either mode, for example to allow an entry fade. Use zero for immediate playback.")]
    [SerializeField, Min(0f)] private float startDelay = 0.5f;
    [Tooltip("Bounds the final decay even if wave speed is zero or changed during play.")]
    [SerializeField, Min(0f)] private float maximumTailDuration = 5f;

    // Preserve older scene/prefab instances, including unsaved instances in an open editor.
    [SerializeField, HideInInspector, FormerlySerializedAs("audioSource")]
    private AudioSource legacyAudioSource;
    [SerializeField, HideInInspector, FormerlySerializedAs("audioTrigger")]
    private AcousticAudioTrigger legacyAudioTrigger;
    [SerializeField, HideInInspector, FormerlySerializedAs("listeningDuration")]
    private float legacyListeningDuration = 20f;

    [Header("Camera rendering")]
    [Tooltip("Include the centre, left and right eye cameras for either XR camera mode.")]
    [SerializeField] private Camera[] playerCameras;
    [SerializeField] private UniversalRendererData audioRendererData;
    [Tooltip("Index of the C6 audio renderer in each supported URP quality asset.")]
    [SerializeField, Min(0)] private int audioRendererIndex = 2;
    [Tooltip("The cameras' normal renderer selection. -1 restores the pipeline default.")]
    [SerializeField] private int normalRendererIndex = -1;
    [SerializeField] private string highlightFeatureName = "AudioExteriorHighlight";

    private Coroutine _listeningRoutine;
    private RenderObjects _highlightFeature;
    private Material _originalOverrideMaterial;
    private Material _originalWaveMaterial;
    private Material _runtimeMaterial;
    private Transform _originalWaveOrigin;
    private int[] _originalCullingMasks;
    private bool _ownsRendering;
    private AudioStep[] _activeSteps;
    private AudioSource _playingSource;
    private Animation _playingAnimation;
    private bool _restoreSourceLoop;
    private bool _originalSourceLoop;
    private bool _sequenceControlledActivation;

    public override bool UsesSequenceControl => IsActive
        ? _sequenceControlledActivation
        : activationMode == ActivationMode.SignalControlled;
    protected override bool AllowInteractionTimeout => _sequenceControlledActivation;

    private void OnValidate()
    {
        MigrateLegacySource();
    }

    private void MigrateLegacySource()
    {
        if (audioSteps == null) audioSteps = new List<AudioStep>();
        if (audioSteps.Count != 0 || legacyAudioSource == null) return;
        audioSteps.Add(new AudioStep
        {
            label = legacyAudioSource.name,
            audioSource = legacyAudioSource,
            audioTrigger = legacyAudioTrigger,
            playbackMode = PlaybackMode.UseAudioSourceSetting,
            loopDuration = Mathf.Max(0.1f, legacyListeningDuration)
        });
        legacyAudioSource = null;
        legacyAudioTrigger = null;
    }

    protected override void Awake()
    {
        MigrateLegacySource();
        base.Awake();
        if (revealRoot != null) revealRoot.SetActive(false);
        PrepareSources(audioSteps);
    }

    private void OnEnable()
    {
        // Timeline edit-mode preview must not start audio or create runtime materials.
        if (Application.isPlaying && activationMode == ActivationMode.GameObjectControlled)
            Activate();
    }

    public override void Activate()
    {
        if (IsActive) return;
        // Keep ownership stable for this run if the Inspector mode changes during play.
        _sequenceControlledActivation = UsesSequenceControl;
        MigrateLegacySource();
        _activeSteps = audioSteps.ToArray();
        PrepareSources(_activeSteps);
        base.Activate();
        _listeningRoutine = StartCoroutine(RunListeningSequence());
    }

    private IEnumerator RunListeningSequence()
    {
        // SequenceBrain subscribes to Completed after Activate returns. Defer even
        // a configuration-failure completion so the sequence cannot get stranded.
        yield return null;

        if (!TryPrepareRendering())
        {
            _listeningRoutine = null;
            FinishPlayback();
            yield break;
        }

        revealRoot.SetActive(true);
        waveController.enabled = true;
        waveController.ResetWaves();

        // Let component Start methods initialize before any sound can emit waves.
        yield return null;
        if (startDelay > 0f) yield return new WaitForSeconds(startDelay);

        bool playedSource = false;
        foreach (AudioStep step in _activeSteps)
        {
            if (!CanPlay(step)) continue;
            if (playedSource && intervalBetweenSources > 0f)
                yield return new WaitForSeconds(intervalBetweenSources);
            // The object may have been disabled or removed during the interval.
            if (!CanPlay(step)) continue;

            // A single shader origin is shared by all waves. Clear old pulses before
            // moving it, rather than making travelling waves jump to the next source.
            waveController.ResetWaves();
            waveController.waveOrigin = step.waveOrigin != null ? step.waveOrigin : step.audioSource.transform;

            _playingSource = step.audioSource;
            _originalSourceLoop = _playingSource.loop;
            _restoreSourceLoop = step.playbackMode != PlaybackMode.UseAudioSourceSetting;
            if (_restoreSourceLoop)
                _playingSource.loop = step.playbackMode == PlaybackMode.LoopForDuration;

            step.audioTrigger.audioSource = _playingSource;
            step.audioTrigger.waveController = waveController;
            step.audioTrigger.audioReactive = true;
            step.audioTrigger.enabled = true;
            StartStepAnimation(step.playbackAnimation);
            _playingSource.Play();
            playedSource = true;

            float playbackTime = 0f;
            // Play() with loop=false is a single playback of the assigned clip. Using
            // isPlaying also respects pitch and early stops; no guessed clip timer.
            do
            {
                yield return null;
                playbackTime += Time.deltaTime;
            }
            while (_playingSource != null && _playingSource.isActiveAndEnabled &&
                _playingSource.isPlaying && (!_playingSource.loop ||
                playbackTime < Mathf.Max(0.1f, step.loopDuration)));

            StopSound();
        }

        float elapsed = 0f;
        while (waveController.HasActiveWaves && elapsed < maximumTailDuration)
        {
            elapsed += Time.deltaTime;
            yield return null;
        }

        waveController.ResetWaves();
        _listeningRoutine = null;
        FinishPlayback();
    }

    private void FinishPlayback()
    {
        // In GameObject mode, keep the reveal window active but idle until disabled.
        // No completion event is sent to SequenceBrain and no automatic restart occurs.
        if (_sequenceControlledActivation) Complete();
    }

    private bool TryPrepareRendering()
    {
        if (revealRoot == null || revealRoot == gameObject || _activeSteps == null ||
            _activeSteps.Length == 0 || waveController == null || waveController.waveMaterial == null ||
            audioRendererData == null || playerCameras == null || playerCameras.Length == 0)
        {
            Debug.LogWarning($"{name}: Audio reveal wiring is incomplete; playback was skipped.", this);
            return false;
        }

        int exteriorLayer = LayerMask.NameToLayer("Audio_Exterior");
        if (exteriorLayer < 0 || UniversalRenderPipeline.asset == null)
        {
            Debug.LogWarning($"{name}: Audio reveal requires URP and the Audio_Exterior layer.", this);
            return false;
        }

        var rendererDataList = UniversalRenderPipeline.asset.rendererDataList;
        if (audioRendererIndex < 0 || audioRendererIndex >= rendererDataList.Length ||
            rendererDataList[audioRendererIndex] != audioRendererData)
        {
            Debug.LogWarning($"{name}: The current quality profile is missing the configured C6 audio renderer.", this);
            return false;
        }

        foreach (Camera playerCamera in playerCameras)
        {
            if (playerCamera == null || !playerCamera.TryGetComponent<UniversalAdditionalCameraData>(out _))
            {
                Debug.LogWarning($"{name}: Assign URP data on every player camera.", this);
                return false;
            }
        }

        _highlightFeature = null;
        foreach (ScriptableRendererFeature feature in audioRendererData.rendererFeatures)
        {
            if (feature is RenderObjects renderObjects && feature.name == highlightFeatureName)
            {
                _highlightFeature = renderObjects;
                break;
            }
        }

        if (_highlightFeature == null || !_highlightFeature.isActive)
        {
            Debug.LogWarning($"{name}: The audio renderer has no active {highlightFeatureName} feature.", this);
            return false;
        }

        _originalOverrideMaterial = _highlightFeature.settings.overrideMaterial;
        _originalWaveMaterial = waveController.waveMaterial;
        _originalWaveOrigin = waveController.waveOrigin;
        // Start/Update on the controller require an origin, even before the first sound.
        if (waveController.waveOrigin == null) waveController.waveOrigin = transform;
        _runtimeMaterial = new Material(_originalWaveMaterial)
        {
            name = "C6 Audio Reveal (runtime)",
            hideFlags = HideFlags.DontSave
        };
        _originalCullingMasks = new int[playerCameras.Length];
        for (int i = 0; i < playerCameras.Length; i++)
            _originalCullingMasks[i] = playerCameras[i].cullingMask;
        _ownsRendering = true;

        waveController.waveMaterial = _runtimeMaterial;
        waveController.ResetWaves();
        _highlightFeature.settings.overrideMaterial = _runtimeMaterial;
        // RenderObjects caches its material in Create(), not in AddRenderPasses().
        _highlightFeature.Create();

        foreach (Camera playerCamera in playerCameras)
        {
            playerCamera.cullingMask |= 1 << exteriorLayer;
            playerCamera.GetUniversalAdditionalCameraData().SetRenderer(audioRendererIndex);
        }
        return true;
    }

    protected override void OnInteractionTimedOut()
    {
        if (!_sequenceControlledActivation) return;
        StopListeningRoutine();
        StopSound();
        if (waveController != null) waveController.ResetWaves();
        Complete();
    }

    public override void Deactivate()
    {
        Cleanup();
        base.Deactivate();
    }

    private void OnDisable()
    {
        Cleanup();
        if (!IsActive) return;
        // Only a signal-controlled activation owns the paused narrative director.
        if (_sequenceControlledActivation && Application.isPlaying && !IsComplete) Complete();
        base.Deactivate();
    }

    private void StopListeningRoutine()
    {
        if (_listeningRoutine == null) return;
        StopCoroutine(_listeningRoutine);
        _listeningRoutine = null;
    }

    private void StopSound()
    {
        if (_playingAnimation != null)
        {
            _playingAnimation.Stop();
            _playingAnimation.enabled = false;
            _playingAnimation = null;
        }
        if (_activeSteps != null)
        {
            foreach (AudioStep step in _activeSteps)
            {
                if (step?.audioTrigger != null) step.audioTrigger.enabled = false;
                if (step?.audioSource != null) step.audioSource.Stop();
            }
        }
        if (_playingSource != null && _restoreSourceLoop)
            _playingSource.loop = _originalSourceLoop;
        _playingSource = null;
        _restoreSourceLoop = false;
    }

    private void PrepareSources(IEnumerable<AudioStep> steps)
    {
        foreach (AudioStep step in steps)
        {
            if (step == null) continue;
            if (step.playbackAnimation != null)
            {
                // Prepare before revealRoot is enabled, so later entries cannot fly
                // away while waiting for earlier sounds and their intervals.
                step.playbackAnimation.playAutomatically = false;
                step.playbackAnimation.Stop();
                step.playbackAnimation.enabled = false;
            }
            if (step.audioSource != null)
            {
                step.audioSource.playOnAwake = false;
                step.audioSource.Stop();
            }
            if (step.audioTrigger != null)
            {
                step.audioTrigger.enabled = false;
                step.audioTrigger.audioSource = step.audioSource;
                step.audioTrigger.waveController = waveController;
            }
        }
    }

    private void StartStepAnimation(Animation animation)
    {
        if (animation == null) return;
        if (animation.clip == null || !animation.gameObject.activeInHierarchy)
        {
            Debug.LogWarning($"{name}: The step animation has no default clip or is inactive; audio will still play.", this);
            return;
        }

        animation.enabled = true;
        animation.Stop();
        if (!animation.Play(animation.clip.name))
        {
            animation.enabled = false;
            Debug.LogWarning($"{name}: Could not play the step animation's default clip; audio will still play.", this);
            return;
        }

        animation[animation.clip.name].time = 0f;
        // Apply the first pose immediately, before audio emits waves at this origin.
        animation.Sample();
        _playingAnimation = animation;
    }

    private bool CanPlay(AudioStep step)
    {
        if (step != null && step.audioSource != null && step.audioSource.clip != null &&
            step.audioSource.isActiveAndEnabled && step.audioTrigger != null &&
            step.audioTrigger.gameObject.activeInHierarchy)
            return true;

        Debug.LogWarning($"{name}: Skipping audio step '{step?.label}' because its source, clip or trigger is missing or inactive.", this);
        return false;
    }

    private void Cleanup()
    {
        StopListeningRoutine();
        StopSound();
        if (waveController != null) waveController.ResetWaves();
        if (revealRoot != null && revealRoot != gameObject) revealRoot.SetActive(false);

        if (!_ownsRendering) return;
        _ownsRendering = false;
        for (int i = 0; i < playerCameras.Length; i++)
        {
            Camera playerCamera = playerCameras[i];
            if (playerCamera == null) continue;
            playerCamera.cullingMask = _originalCullingMasks[i];
            playerCamera.GetUniversalAdditionalCameraData().SetRenderer(normalRendererIndex);
        }

        if (_highlightFeature != null)
        {
            _highlightFeature.settings.overrideMaterial = _originalOverrideMaterial;
            _highlightFeature.Create();
        }
        if (waveController != null)
        {
            waveController.waveMaterial = _originalWaveMaterial;
            waveController.waveOrigin = _originalWaveOrigin;
        }
        if (_runtimeMaterial != null) Destroy(_runtimeMaterial);
        _runtimeMaterial = null;
    }
}
