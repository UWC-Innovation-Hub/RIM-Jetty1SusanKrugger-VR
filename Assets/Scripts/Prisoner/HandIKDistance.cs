using System.Collections;
using UnityEngine;
using UnityEngine.Animations.Rigging;
using UnityEngine.Events;

public class HandIKDistance : InteractionModuleBase
{
    [Header("References")]
    [SerializeField] public Transform playerHand;
    [SerializeField] public Transform targetHand;
    [SerializeField] public TwoBoneIKConstraint ikConstraint;

    [Header("Position Weight")]
    [SerializeField] public Transform positionCenter;
    [SerializeField] public float positionMinDistance = 0.2f;
    [SerializeField] public float positionMaxDistance = 0.5f;
    [SerializeField] public float positionWeightSpeed = 2f;

    [Header("Rotation Weight")]
    [SerializeField] public Transform rotationCenter;
    [SerializeField] public float rotationMinDistance = 0.2f;
    [SerializeField] public float rotationMaxDistance = 0.5f;
    [SerializeField] public float rotationWeightSpeed = 2f;

    [Header("Handshake")]
    [SerializeField] public float handshakeTouchDistance = 0.1f;
    [SerializeField] public float handshakeTime = 2f;
    [SerializeField] private float fadeOutSpeed = 2f;


    [Header("Result")]
    public bool Shaken_Prisoner_hand = false;
    [SerializeField] private UnityEvent onHandshakeComplete;

    private Coroutine _routine;

    //private float handshakeTimer;
    //private bool handshakeStarted = false;
    //private bool handshakeFinished = false;

    public override void Activate()
    {
        base.Activate();

        Shaken_Prisoner_hand = false;

        if (!HasRequiredReferences())
        {
            Complete();
            return;
        }

        SetWeights(0f, 0f);
        _routine = StartCoroutine(HandshakeRoutine());
    }

    public override void Deactivate()
    {
        if (_routine != null)
        {
            StopCoroutine(_routine);
            _routine = null;
        }

        if (ikConstraint != null)
        {
            SetWeights(0f, 0f);
        }

        base.Deactivate();
    }

    private IEnumerator HandshakeRoutine()
    {
        while (IsActive && Vector3.Distance(playerHand.position, targetHand.position) > handshakeTouchDistance)
        {
            UpdateDistanceIK();
            yield return null;
        }

        if (!IsActive)
        {
            yield break;
        }

        SetWeights(1f, 1f);
        yield return new WaitForSeconds(handshakeTime);

        while (IsActive && (ikConstraint.data.targetPositionWeight > 0f || ikConstraint.data.targetRotationWeight > 0f))
        {
            float step = fadeOutSpeed * Time.deltaTime;
            SetWeights(Mathf.MoveTowards(ikConstraint.data.targetPositionWeight, 0f, step), Mathf.MoveTowards(ikConstraint.data.targetRotationWeight, 0f, step));
            yield return null;
        }

        _routine = null;

        if (!IsActive)
        {
            yield break;
        }

        Shaken_Prisoner_hand = true;
        onHandshakeComplete?.Invoke();
        Complete();
    }

    private void UpdateDistanceIK()
    {
        float posTarget = Mathf.InverseLerp(positionMaxDistance, positionMinDistance, Vector3.Distance(playerHand.position, positionCenter.position));
        float rotTarget = Mathf.InverseLerp(rotationMaxDistance, rotationMinDistance, Vector3.Distance(playerHand.position, rotationCenter.position));

        SetWeights(Mathf.MoveTowards(ikConstraint.data.targetPositionWeight, posTarget, positionWeightSpeed * Time.deltaTime), Mathf.MoveTowards(ikConstraint.data.targetRotationWeight, rotTarget, rotationWeightSpeed * Time.deltaTime));
    }

    private void SetWeights(float pos, float rot)
    {
        ikConstraint.data.targetPositionWeight = pos;
        ikConstraint.data.targetPositionWeight = rot;
    }

    private bool HasRequiredReferences()
    {
        return playerHand != null && targetHand != null && ikConstraint != null && positionCenter != null && rotationCenter != null;
    }
}