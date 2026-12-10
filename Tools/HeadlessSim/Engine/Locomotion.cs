// HeadlessSim: stand-ins for the XR Interaction Toolkit 3.x locomotion types (mediator, body
// transformer, move / turn / teleportation providers, teleportation area and anchor) and for the
// input reader the providers use. Not part of the Unity project.
//
// Type names, namespaces, member names and default values were checked against the sources of
// com.unity.xr.interaction.toolkit 3.6.1 (Runtime/Locomotion/**, Runtime/Inputs/Readers/**).
// Behaviour is reduced to what the project checks need: a teleport request moves the XR Origin
// so that the camera stands on the destination, and turns it when the destination asks for it.
using System;
using System.Collections.Generic;
using HeadlessSim;
using Unity.XR.CoreUtils;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Readers;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

namespace UnityEngine.InputSystem
{
    /// <summary>Just enough of an Input System action to be created, bound and stored in a component.</summary>
    [Serializable]
    public class InputAction
    {
        [SerializeField] private string m_Name;
        [SerializeField] private List<string> m_Bindings = new List<string>();
        public InputAction() { }
        public InputAction(string name) { m_Name = name; }
        public string name => m_Name;
        public bool enabled { get; private set; }
        /// <summary>Simulator: binding paths added to the action, in order.</summary>
        public List<string> SimBindingPaths => m_Bindings;
        public InputAction AddBinding(string path, string interactions = null, string processors = null, string groups = null) { m_Bindings.Add(path); return this; }
        public void Enable() { enabled = true; }
        public void Disable() { enabled = false; }
    }
}

namespace UnityEngine.XR.Interaction.Toolkit.Inputs.Readers
{
    [Serializable]
    public abstract class XRInputValueReader
    {
        public enum InputSourceMode { Unused, InputAction, InputActionReference, ObjectReference, ManualValue }

        [SerializeField] private protected InputSourceMode m_InputSourceMode = InputSourceMode.InputActionReference;
        [SerializeField] private protected InputAction m_InputAction;

        public InputSourceMode inputSourceMode { get => m_InputSourceMode; set => m_InputSourceMode = value; }
        public InputAction inputAction { get => m_InputAction; set => m_InputAction = value; }

        public void EnableDirectActionIfModeUsed() { if (m_InputSourceMode == InputSourceMode.InputAction) m_InputAction?.Enable(); }
        public void DisableDirectActionIfModeUsed() { if (m_InputSourceMode == InputSourceMode.InputAction) m_InputAction?.Disable(); }
    }

    [Serializable]
    public class XRInputValueReader<TValue> : XRInputValueReader where TValue : struct
    {
        public XRInputValueReader() { }
        public XRInputValueReader(string name = null, InputSourceMode inputSourceMode = InputSourceMode.InputActionReference)
        {
            m_InputAction = new InputAction(name);
            m_InputSourceMode = inputSourceMode;
        }

        /// <summary>Simulator: no device is connected, so every reader returns the default value.</summary>
        public TValue ReadValue() => default(TValue);
    }
}

namespace UnityEngine.XR.Interaction.Toolkit.Locomotion
{
    /// <summary>Moves the XR Origin on behalf of the locomotion providers.</summary>
    public class XRBodyTransformer : MonoBehaviour
    {
        [SerializeField] private XROrigin m_XROrigin;
        [SerializeField] private bool m_UseCharacterControllerIfExists = true;

        public XROrigin xrOrigin { get => m_XROrigin; set => m_XROrigin = value; }
        public bool useCharacterControllerIfExists { get => m_UseCharacterControllerIfExists; set => m_UseCharacterControllerIfExists = value; }

        protected virtual void OnEnable()
        {
            if (m_XROrigin != null) return;
            foreach (XROrigin origin in Simulation.FindAll<XROrigin>(false)) { m_XROrigin = origin; return; }
            Debug.LogError("XR Body Transformer requires an XR Origin in the scene.", this);
            enabled = false;
        }
    }

    [RequireComponent(typeof(XRBodyTransformer))]
    public class LocomotionMediator : MonoBehaviour
    {
        public XRBodyTransformer bodyTransformer => GetComponent<XRBodyTransformer>();
        public XROrigin xrOrigin
        {
            get { XRBodyTransformer transformer = bodyTransformer; return transformer != null ? transformer.xrOrigin : null; }
            set { XRBodyTransformer transformer = bodyTransformer; if (transformer != null) transformer.xrOrigin = value; }
        }
    }

    public abstract class LocomotionProvider : MonoBehaviour
    {
        [SerializeField] private LocomotionMediator m_Mediator;
        [SerializeField] private int m_TransformationPriority;

        public LocomotionMediator mediator { get => m_Mediator; set => m_Mediator = value; }
        public int transformationPriority { get => m_TransformationPriority; set => m_TransformationPriority = value; }
        public virtual bool canStartMoving => true;

        protected virtual void Awake() { FindDependencies(); }

        protected virtual void OnEnable()
        {
            FindDependencies();
            if (m_Mediator != null) return;
            Debug.LogError("Locomotion Provider requires a Locomotion Mediator or Locomotion System (legacy) in the scene.", this);
            enabled = false;
        }

        protected virtual void OnDisable() { }

        // Like XRI: a provider without a mediator looks for one on its parents, then in the scene.
        private void FindDependencies()
        {
            if (m_Mediator != null) return;
            m_Mediator = GetComponentInParent<LocomotionMediator>();
            if (m_Mediator != null) return;
            foreach (LocomotionMediator found in Simulation.FindAll<LocomotionMediator>(false)) { m_Mediator = found; return; }
        }
    }

    namespace Movement
    {
        public class ContinuousMoveProvider : LocomotionProvider
        {
            [SerializeField] private float m_MoveSpeed = 1f;
            [SerializeField] private float m_InAirControlModifier = 0.5f;
            [SerializeField] private bool m_EnableStrafe = true;
            [SerializeField] private bool m_EnableFly;
            [SerializeField] private Transform m_ForwardSource;
            [SerializeField] private XRInputValueReader<Vector2> m_LeftHandMoveInput = new XRInputValueReader<Vector2>("Left Hand Move");
            [SerializeField] private XRInputValueReader<Vector2> m_RightHandMoveInput = new XRInputValueReader<Vector2>("Right Hand Move");

            public float moveSpeed { get => m_MoveSpeed; set => m_MoveSpeed = value; }
            public float inAirControlModifier { get => m_InAirControlModifier; set => m_InAirControlModifier = value; }
            public bool enableStrafe { get => m_EnableStrafe; set => m_EnableStrafe = value; }
            public bool enableFly { get => m_EnableFly; set => m_EnableFly = value; }
            public Transform forwardSource { get => m_ForwardSource; set => m_ForwardSource = value; }
            public XRInputValueReader<Vector2> leftHandMoveInput { get => m_LeftHandMoveInput; set => m_LeftHandMoveInput = value; }
            public XRInputValueReader<Vector2> rightHandMoveInput { get => m_RightHandMoveInput; set => m_RightHandMoveInput = value; }

            protected override void OnEnable()
            {
                base.OnEnable();
                m_LeftHandMoveInput.EnableDirectActionIfModeUsed();
                m_RightHandMoveInput.EnableDirectActionIfModeUsed();
            }
        }
    }

    namespace Turning
    {
        public class SnapTurnProvider : LocomotionProvider
        {
            [SerializeField] private float m_TurnAmount = 45f;
            [SerializeField] private float m_DebounceTime = 0.5f;
            [SerializeField] private bool m_EnableTurnLeftRight = true;
            [SerializeField] private bool m_EnableTurnAround = true;
            [SerializeField] private float m_DelayTime;
            [SerializeField] private XRInputValueReader<Vector2> m_LeftHandTurnInput = new XRInputValueReader<Vector2>("Left Hand Snap Turn");
            [SerializeField] private XRInputValueReader<Vector2> m_RightHandTurnInput = new XRInputValueReader<Vector2>("Right Hand Snap Turn");

            public float turnAmount { get => m_TurnAmount; set => m_TurnAmount = value; }
            public float debounceTime { get => m_DebounceTime; set => m_DebounceTime = value; }
            public bool enableTurnLeftRight { get => m_EnableTurnLeftRight; set => m_EnableTurnLeftRight = value; }
            public bool enableTurnAround { get => m_EnableTurnAround; set => m_EnableTurnAround = value; }
            public float delayTime { get => m_DelayTime; set => m_DelayTime = value; }
            public XRInputValueReader<Vector2> leftHandTurnInput { get => m_LeftHandTurnInput; set => m_LeftHandTurnInput = value; }
            public XRInputValueReader<Vector2> rightHandTurnInput { get => m_RightHandTurnInput; set => m_RightHandTurnInput = value; }

            protected override void OnEnable()
            {
                base.OnEnable();
                m_LeftHandTurnInput.EnableDirectActionIfModeUsed();
                m_RightHandTurnInput.EnableDirectActionIfModeUsed();
            }
        }

        public class ContinuousTurnProvider : LocomotionProvider
        {
            [SerializeField] private float m_TurnSpeed = 60f;
            [SerializeField] private bool m_EnableTurnLeftRight = true;
            [SerializeField] private bool m_EnableTurnAround;
            [SerializeField] private XRInputValueReader<Vector2> m_LeftHandTurnInput = new XRInputValueReader<Vector2>("Left Hand Turn");
            [SerializeField] private XRInputValueReader<Vector2> m_RightHandTurnInput = new XRInputValueReader<Vector2>("Right Hand Turn");

            public float turnSpeed { get => m_TurnSpeed; set => m_TurnSpeed = value; }
            public bool enableTurnLeftRight { get => m_EnableTurnLeftRight; set => m_EnableTurnLeftRight = value; }
            public bool enableTurnAround { get => m_EnableTurnAround; set => m_EnableTurnAround = value; }
            public XRInputValueReader<Vector2> leftHandTurnInput { get => m_LeftHandTurnInput; set => m_LeftHandTurnInput = value; }
            public XRInputValueReader<Vector2> rightHandTurnInput { get => m_RightHandTurnInput; set => m_RightHandTurnInput = value; }
        }
    }

    namespace Teleportation
    {
        public enum MatchOrientation { WorldSpaceUp, TargetUp, TargetUpAndForward, None }

        public struct TeleportRequest
        {
            public Vector3 destinationPosition;
            public Quaternion destinationRotation;
            public float requestTime;
            public MatchOrientation matchOrientation;
        }

        /// <summary>
        /// Applies queued teleport requests. Like XRI, a request is carried out in the provider's
        /// next Update: the XR Origin is moved so that the camera stands above the destination and,
        /// for <see cref="MatchOrientation.TargetUpAndForward"/>, turned so that the camera looks
        /// along the destination's forward direction.
        /// </summary>
        public class TeleportationProvider : LocomotionProvider
        {
            [SerializeField] private float m_DelayTime;
            [NonSerialized] private TeleportRequest pending;
            [NonSerialized] private bool hasPending;

            public float delayTime { get => m_DelayTime; set => m_DelayTime = value; }

            /// <summary>Simulator: number of teleports carried out since the scene started.</summary>
            public int SimTeleportCount { get; private set; }

            public virtual bool QueueTeleportRequest(TeleportRequest teleportRequest)
            {
                pending = teleportRequest;
                hasPending = true;
                return true;
            }

            protected virtual void Update()
            {
                if (!hasPending) return;
                hasPending = false;

                XROrigin origin = mediator != null ? mediator.xrOrigin : null;
                if (origin == null) return;

                Transform rig = origin.transform;
                Transform camera = origin.Camera != null ? origin.Camera.transform : rig;

                if (pending.matchOrientation == MatchOrientation.TargetUpAndForward)
                {
                    Vector3 from = Vector3.ProjectOnPlane(camera.forward, Vector3.up);
                    Vector3 to = Vector3.ProjectOnPlane(pending.destinationRotation * Vector3.forward, Vector3.up);
                    if (from.sqrMagnitude > 1e-6f && to.sqrMagnitude > 1e-6f)
                    {
                        rig.RotateAround(camera.position, Vector3.up, Vector3.SignedAngle(from, to, Vector3.up));
                    }
                }

                Vector3 bodyOnGround = new Vector3(camera.position.x, rig.position.y, camera.position.z);
                rig.position += pending.destinationPosition - bodyOnGround;
                SimTeleportCount++;
            }
        }

        public abstract class BaseTeleportationInteractable : XRBaseInteractable
        {
            public enum TeleportTrigger { OnSelectExited, OnSelectEntered, OnActivated, OnDeactivated }

            [SerializeField] private TeleportationProvider m_TeleportationProvider;
            [SerializeField] private MatchOrientation m_MatchOrientation = MatchOrientation.WorldSpaceUp;
            [SerializeField] private bool m_MatchDirectionalInput;
            [SerializeField] private TeleportTrigger m_TeleportTrigger = TeleportTrigger.OnSelectExited;
            [SerializeField] private bool m_FilterSelectionByHitNormal;
            [SerializeField] private float m_UpNormalToleranceDegrees = 30f;

            public TeleportationProvider teleportationProvider { get => m_TeleportationProvider; set => m_TeleportationProvider = value; }
            public MatchOrientation matchOrientation { get => m_MatchOrientation; set => m_MatchOrientation = value; }
            public bool matchDirectionalInput { get => m_MatchDirectionalInput; set => m_MatchDirectionalInput = value; }
            public TeleportTrigger teleportTrigger { get => m_TeleportTrigger; set => m_TeleportTrigger = value; }
            public bool filterSelectionByHitNormal { get => m_FilterSelectionByHitNormal; set => m_FilterSelectionByHitNormal = value; }
            public float upNormalToleranceDegrees { get => m_UpNormalToleranceDegrees; set => m_UpNormalToleranceDegrees = value; }

            protected override void Awake()
            {
                base.Awake();
                if (m_TeleportationProvider != null) return;
                foreach (TeleportationProvider provider in Simulation.FindAll<TeleportationProvider>(false)) { m_TeleportationProvider = provider; break; }
            }

            protected override void Reset()
            {
                base.Reset();
                selectMode = InteractableSelectMode.Multiple;
            }

            protected virtual bool GenerateTeleportRequest(IXRInteractor interactor, RaycastHit raycastHit, ref TeleportRequest teleportRequest) => false;

            /// <summary>Like XRI: without an interactor the request is generated without a ray cast hit.</summary>
            protected bool SendTeleportRequest(IXRInteractor interactor) => SimSendTeleportRequest(default(RaycastHit));

            /// <summary>
            /// Simulator: what happens when a teleport ray that hit <paramref name="raycastHit"/> is
            /// released on this destination. Returns false when no teleport was queued.
            /// </summary>
            public bool SimSendTeleportRequest(RaycastHit raycastHit)
            {
                if (!isActiveAndEnabled || m_TeleportationProvider == null) return false;
                var request = new TeleportRequest { matchOrientation = m_MatchOrientation, requestTime = Time.time };
                if (!GenerateTeleportRequest(null, raycastHit, ref request)) return false;
                return m_TeleportationProvider.QueueTeleportRequest(request);
            }
        }

        public class TeleportationArea : BaseTeleportationInteractable
        {
            protected override bool GenerateTeleportRequest(IXRInteractor interactor, RaycastHit raycastHit, ref TeleportRequest teleportRequest)
            {
                if (raycastHit.collider == null) return false;
                teleportRequest.destinationPosition = raycastHit.point;
                teleportRequest.destinationRotation = transform.rotation;
                return true;
            }
        }

        public class TeleportationAnchor : BaseTeleportationInteractable
        {
            [SerializeField] private Transform m_TeleportAnchorTransform;

            public Transform teleportAnchorTransform { get => m_TeleportAnchorTransform; set => m_TeleportAnchorTransform = value; }

            protected override void Reset()
            {
                base.Reset();
                m_TeleportAnchorTransform = transform;
            }

            public override Transform GetAttachTransform(IXRInteractor interactor) => m_TeleportAnchorTransform != null ? m_TeleportAnchorTransform : transform;

            /// <summary>Teleports the user to this anchor (same public method as in XRI).</summary>
            public void RequestTeleport() => SendTeleportRequest(null);

            protected override bool GenerateTeleportRequest(IXRInteractor interactor, RaycastHit raycastHit, ref TeleportRequest teleportRequest)
            {
                if (m_TeleportAnchorTransform == null) return false;
                teleportRequest.destinationPosition = m_TeleportAnchorTransform.position;
                teleportRequest.destinationRotation = m_TeleportAnchorTransform.rotation;
                return true;
            }
        }
    }
}
