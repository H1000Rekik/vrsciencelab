using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Inputs.Readers;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Movement;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Teleportation;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Turning;

namespace VRScienceLab.Module2.EditorTools
{
    // How the user moves through the laboratory (XR Interaction Toolkit 3.x locomotion):
    //
    //   Teleportation   the floor is a TeleportationArea; three TeleportationAnchors stand in front
    //                   of the digital scale, the heating station and the storage cabinet and turn
    //                   the user toward the equipment. Benches, cabinets and walls carry no
    //                   teleportation component, so the teleport ray is blocked (invalid) on them.
    //   Locomotion      continuous move (left stick), turn (right stick) and the TeleportationProvider
    //                   come with the Starter Assets rig. EnsureLocomotion checks that they are really
    //                   there, adds whatever is missing and prints one summary line.
    //
    // Destinations and the Starter Assets "Teleport Interactor" meet on interaction layer 31
    // ("Teleport"): the hands' Near-Far Interactors only select layer 0 ("Default"), so a hand
    // can never grab the floor and the teleport ray can never grab a beaker.
    public static partial class Module2SceneBuilder
    {
        private const string TeleportLayerName = "Teleport";
        private const int TeleportLayerIndex = 31;
        private const string InteractionLayerSettingsPath = "Assets/XRI/Settings/Resources/InteractionLayerSettings.asset";

        // Teleport anchors: a 0.6 m square target on the floor with a 0.2 m disc drawn on it.
        private const float TeleportAnchorHalfSize = 0.3f, TeleportPadRadius = 0.2f, TeleportAnchorHeight = 0.012f;

        // The cabinet doors are 0.45 m wide: at 0.8 m from the front the user stands clear of their swing.
        private const float CabinetTeleportStandOff = 0.8f;

        // Values used only for components the builder has to add itself (rig without locomotion).
        private const float FallbackMoveSpeed = 1.5f, FallbackSnapTurnDegrees = 45f;
        private const float FallbackBodyHeight = 1.7f, FallbackBodyRadius = 0.2f, FallbackBodySkin = 0.02f;

        // ------------------------------------------------------------------
        // Interaction layer
        // ------------------------------------------------------------------

        /// <summary>
        /// Interaction layer mask shared by every teleport destination. The layer must be number 31
        /// and be called "Teleport", which is what the Starter Assets Teleport Interactor selects.
        /// </summary>
        private static InteractionLayerMask ResolveTeleportInteractionLayers()
        {
            int mask = InteractionLayerMask.GetMask(TeleportLayerName);
            if (mask == 0 && TryNameTeleportInteractionLayer()) mask = InteractionLayerMask.GetMask(TeleportLayerName);
            if (mask != 0) return mask;

            Debug.LogError("[Module2SceneBuilder] Interaction layer 31 is not named 'Teleport'. Open Edit > Project Settings > XR Interaction Toolkit > " +
                           "Interaction Layers and name layer 31 'Teleport' (or Project Settings > XR Plug-in Management > Project Validation > Fix All), " +
                           "then run Build Lab Scene again. Until then the teleport destinations use layer 31 by its number.");
            return 1 << TeleportLayerIndex;
        }

        /// <summary>
        /// Names interaction layer 31 "Teleport" when it has no name yet, exactly like the fix offered
        /// by the Starter Assets project validation. A layer that already has another name is left alone.
        /// </summary>
        private static bool TryNameTeleportInteractionLayer()
        {
            InteractionLayerMask.LayerToName(TeleportLayerIndex); // makes the toolkit create its settings asset in a fresh project
            ScriptableObject settings = AssetDatabase.LoadAssetAtPath<ScriptableObject>(InteractionLayerSettingsPath);
            if (settings == null) return false;

            var serialized = new SerializedObject(settings);
            SerializedProperty names = serialized.FindProperty("m_LayerNames");
            if (names == null || names.arraySize <= TeleportLayerIndex) return false;

            SerializedProperty element = names.GetArrayElementAtIndex(TeleportLayerIndex);
            if (!string.IsNullOrEmpty(element.stringValue)) return false;

            element.stringValue = TeleportLayerName;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
            Debug.Log("[Module2SceneBuilder] Interaction layer 31 was empty and has been named 'Teleport' (XR Interaction Toolkit > Interaction Layers).");
            return true;
        }

        // ------------------------------------------------------------------
        // Teleport destinations
        // ------------------------------------------------------------------

        private static void ConfigureTeleportDestination(BuildContext context, BaseTeleportationInteractable destination, Collider collider)
        {
            destination.interactionLayers = context.TeleportLayers;
            destination.selectMode = InteractableSelectMode.Multiple; // either hand may aim at it
            destination.teleportTrigger = BaseTeleportationInteractable.TeleportTrigger.OnSelectExited;

            // Only this collider is a destination (never a child added later).
            destination.colliders.Clear();
            destination.colliders.Add(collider);
            EditorUtility.SetDirty(destination);
        }

        /// <summary>Makes the laboratory floor a teleportation area. The user keeps looking the way they were.</summary>
        private static void AddTeleportationArea(BuildContext context, GameObject floor)
        {
            Collider collider = floor.GetComponent<Collider>();
            if (collider == null)
            {
                Debug.LogError("[Module2SceneBuilder] The floor has no collider: it cannot be a teleportation area.");
                return;
            }

            var area = floor.AddComponent<TeleportationArea>();
            area.matchOrientation = MatchOrientation.WorldSpaceUp;
            ConfigureTeleportDestination(context, area, collider);
        }

        /// <summary>
        /// Teleportation anchors in front of the digital scale, the heating station and the storage
        /// cabinet. The positions are derived from the equipment itself: the bench instruments face
        /// the line the user starts on, the cabinet is approached from its door side.
        /// </summary>
        private static void BuildTeleportAnchors(BuildContext context)
        {
            Transform root = new GameObject("Teleport Anchors").transform;

            if (context.Scale != null)
            {
                Vector3 equipment = context.Scale.transform.position;
                CreateTeleportAnchor(context, root, "Digital Scale", new Vector3(equipment.x, 0f, PlayerStart.z), equipment);
            }

            if (context.HeatingStation != null)
            {
                Vector3 equipment = context.HeatingStation.transform.position;
                CreateTeleportAnchor(context, root, "Heating Station", new Vector3(equipment.x, 0f, PlayerStart.z), equipment);
            }

            if (context.CabinetRoot != null)
            {
                // The cabinet's local front is -Z (see BuildLaboratoryCabinet).
                Vector3 equipment = context.CabinetRoot.position;
                Vector3 inFront = equipment - context.CabinetRoot.forward * (CabinetDepth * 0.5f + CabinetTeleportStandOff);
                CreateTeleportAnchor(context, root, "Storage Cabinet", new Vector3(inFront.x, 0f, inFront.z), equipment);
            }
        }

        private static TeleportationAnchor CreateTeleportAnchor(BuildContext context, Transform parent, string equipmentName, Vector3 floorPosition, Vector3 equipmentPosition)
        {
            Palette palette = context.Palette;

            Vector3 toEquipment = equipmentPosition - floorPosition;
            toEquipment.y = 0f;

            GameObject root = CreateRoot("Teleport Anchor - " + equipmentName, parent, floorPosition);
            root.transform.rotation = Quaternion.LookRotation(toEquipment.normalized, Vector3.up);

            // Target of the teleport ray: a thin plate lying on the floor. It is excluded from every
            // collision, so the cart, a dropped beaker and the user's body ignore it; rays still hit it.
            var plate = root.AddComponent<BoxCollider>();
            plate.center = new Vector3(0f, TeleportAnchorHeight * 0.5f, 0f);
            plate.size = new Vector3(TeleportAnchorHalfSize * 2f, TeleportAnchorHeight, TeleportAnchorHalfSize * 2f);
            plate.excludeLayers = ~0;

            // Visible marker, drawn above the robot station rings (which end at 4 mm).
            NoShadows(Lathe("Pad", root.transform, "TeleportPad", CylinderProfile(TeleportPadRadius, 0.003f, 0.001f), new Vector3(0f, 0.005f, 0f), palette.AccentDim, 40));
            NoShadows(Lathe("Ring", root.transform, "TeleportPadRing", RingProfile(TeleportPadRadius, TeleportPadRadius - 0.025f, 0.002f), new Vector3(0f, 0.008f, 0f), palette.Accent, 40));
            NoShadows(Box("Direction", root.transform, new Vector3(0f, 0.009f, TeleportPadRadius * 0.45f), new Vector3(0.05f, 0.002f, 0.11f), palette.Accent, false));

            // Where the user arrives: on the floor, looking at the equipment.
            Transform arrival = CreateChild("Arrival", root.transform, Vector3.zero).transform;

            var anchor = root.AddComponent<TeleportationAnchor>();
            anchor.teleportAnchorTransform = arrival;
            anchor.matchOrientation = MatchOrientation.TargetUpAndForward;
            ConfigureTeleportDestination(context, anchor, plate);
            return anchor;
        }

        // ------------------------------------------------------------------
        // Locomotion of the XR rig
        // ------------------------------------------------------------------

        /// <summary>
        /// Checks that the rig can do what the module needs (continuous move, turn, teleportation,
        /// a body that collides with the walls, one grab interactor and one teleport ray per hand),
        /// adds the locomotion components that are missing and logs one summary line.
        /// Components that come with the Starter Assets rig are left exactly as they are.
        /// </summary>
        private static void EnsureLocomotion(BuildContext context, GameObject rig)
        {
            XROrigin origin = rig != null ? rig.GetComponent<XROrigin>() : null;
            if (origin == null)
            {
                Debug.LogError("[Module2] Locomotion check: the scene has no XR Origin, so Move, Turn, Teleport and Grab are all MISSING. " +
                               "Import the Starter Assets sample (Window > Package Manager > XR Interaction Toolkit > Samples > Starter Assets > Import) and run Build Lab Scene again.");
                return;
            }

            GameObject originObject = origin.Origin != null ? origin.Origin : rig;

            // ---- Body: the CharacterController stops the user at walls and furniture.
            string bodyStatus = "OK";
            if (originObject.GetComponent<CharacterController>() == null)
            {
                var body = originObject.AddComponent<CharacterController>();
                body.height = FallbackBodyHeight;
                body.radius = FallbackBodyRadius;
                body.skinWidth = FallbackBodySkin;
                body.stepOffset = 0.3f;
                body.center = new Vector3(0f, FallbackBodyHeight * 0.5f + FallbackBodySkin, 0f);
                bodyStatus = "ADDED";
            }

            // ---- Mediator + body transformer: every provider moves the XR Origin through them.
            LocomotionMediator mediator = rig.GetComponentInChildren<LocomotionMediator>(true);
            if (mediator == null)
            {
                GameObject locomotion = CreateChild("Locomotion", rig.transform, Vector3.zero);
                mediator = locomotion.AddComponent<LocomotionMediator>(); // brings its XRBodyTransformer along
            }

            XRBodyTransformer transformer = mediator.GetComponent<XRBodyTransformer>();
            if (transformer == null) transformer = mediator.gameObject.AddComponent<XRBodyTransformer>();
            if (transformer.xrOrigin == null || !transformer.useCharacterControllerIfExists)
            {
                if (transformer.xrOrigin == null) transformer.xrOrigin = origin;
                transformer.useCharacterControllerIfExists = true; // moves go through the CharacterController
                MarkModified(transformer);
            }

            // ---- Continuous move (left thumbstick).
            string moveStatus = "OK";
            ContinuousMoveProvider move = rig.GetComponentInChildren<ContinuousMoveProvider>(true);
            if (move == null)
            {
                move = CreateChild("Move", mediator.transform, Vector3.zero).AddComponent<ContinuousMoveProvider>();
                move.mediator = mediator;
                move.moveSpeed = FallbackMoveSpeed;
                move.enableStrafe = true;
                move.forwardSource = origin.Camera != null ? origin.Camera.transform : null;
                move.leftHandMoveInput = CreateThumbstickReader("Left Hand Move", "<XRController>{LeftHand}/{Primary2DAxis}");
                move.rightHandMoveInput = new XRInputValueReader<Vector2>("Right Hand Move", XRInputValueReader.InputSourceMode.Unused);
                moveStatus = "ADDED";
            }

            // ---- Turn (right thumbstick): snap turn or continuous turn, whichever the rig has.
            string turnStatus = "OK";
            if (rig.GetComponentInChildren<SnapTurnProvider>(true) == null && rig.GetComponentInChildren<ContinuousTurnProvider>(true) == null)
            {
                SnapTurnProvider turn = CreateChild("Turn", mediator.transform, Vector3.zero).AddComponent<SnapTurnProvider>();
                turn.mediator = mediator;
                turn.turnAmount = FallbackSnapTurnDegrees;
                turn.enableTurnLeftRight = true;
                turn.enableTurnAround = false;
                turn.leftHandTurnInput = new XRInputValueReader<Vector2>("Left Hand Snap Turn", XRInputValueReader.InputSourceMode.Unused);
                turn.rightHandTurnInput = CreateThumbstickReader("Right Hand Snap Turn", "<XRController>{RightHand}/{Primary2DAxis}");
                turnStatus = "ADDED";
            }

            // ---- Teleportation provider, and every destination of the scene wired to it.
            string teleportStatus = "OK";
            TeleportationProvider teleportation = rig.GetComponentInChildren<TeleportationProvider>(true);
            if (teleportation == null)
            {
                teleportation = CreateChild("Teleportation", mediator.transform, Vector3.zero).AddComponent<TeleportationProvider>();
                teleportation.mediator = mediator;
                teleportStatus = "ADDED";
            }

            BaseTeleportationInteractable[] destinations = Object.FindObjectsByType<BaseTeleportationInteractable>(FindObjectsInactive.Include, FindObjectsSortMode.None);
            foreach (BaseTeleportationInteractable destination in destinations)
            {
                destination.teleportationProvider = teleportation;
                EditorUtility.SetDirty(destination);
            }

            if (destinations.Length == 0) teleportStatus = "NO DESTINATION";

            // ---- Interactors: they come with the controllers of the Starter Assets rig.
            bool leftGrab = false, rightGrab = false, leftRay = false, rightRay = false;
            int teleportLayers = context.TeleportLayers;
            foreach (XRBaseInputInteractor interactor in rig.GetComponentsInChildren<XRBaseInputInteractor>(true))
            {
                int hand = HandOf(interactor.transform, rig.transform);
                if (hand == 0) continue;

                int layers = interactor.interactionLayers;
                bool teleportRay = interactor is XRRayInteractor && (layers & teleportLayers) != 0;
                bool grab = !teleportRay && (layers & 1) != 0 && (interactor is NearFarInteractor || interactor is XRRayInteractor || interactor is XRDirectInteractor);
                if (hand < 0) { leftGrab |= grab; leftRay |= teleportRay; }
                else { rightGrab |= grab; rightRay |= teleportRay; }
            }

            var missing = new List<string>();
            if (!leftGrab) missing.Add("left hand grab interactor");
            if (!rightGrab) missing.Add("right hand grab interactor");
            if (!leftRay && !rightRay) missing.Add("teleport ray interactor");
            if (destinations.Length == 0) missing.Add("teleport destination");

            string summary = $"[Module2] Locomotion check: Move={moveStatus} Turn={turnStatus} Teleport={teleportStatus} CharacterController={bodyStatus} " +
                             $"LeftHand={(leftGrab ? "OK" : "MISSING")} RightHand={(rightGrab ? "OK" : "MISSING")} TeleportRay={(leftRay || rightRay ? "OK" : "MISSING")} " +
                             $"Destinations={destinations.Length}";
            if (missing.Count == 0)
            {
                Debug.Log(summary);
            }
            else
            {
                Debug.LogError(summary + ". Missing: " + string.Join(", ", missing) + ". The hand interactors come with the Starter Assets rig: " +
                               "Window > Package Manager > XR Interaction Toolkit > Samples > Starter Assets > Import, then run Build Lab Scene again.");
            }
        }

        /// <summary>-1 when the transform belongs to the left controller, +1 for the right one, 0 otherwise (by object names, up to the rig).</summary>
        private static int HandOf(Transform transform, Transform rig)
        {
            for (Transform current = transform; current != null && current != rig; current = current.parent)
            {
                if (current.name.Contains("Left")) return -1;
                if (current.name.Contains("Right")) return 1;
            }

            return 0;
        }

        /// <summary>
        /// Thumbstick input that needs no Input Action asset: an action stored in the component and
        /// bound straight to the XR controller. Used only for providers the builder adds itself.
        /// </summary>
        private static XRInputValueReader<Vector2> CreateThumbstickReader(string name, string bindingPath)
        {
            var reader = new XRInputValueReader<Vector2>(name, XRInputValueReader.InputSourceMode.InputAction);
            reader.inputAction.AddBinding(bindingPath);
            return reader;
        }

        /// <summary>Marks a component changed by code so the change is saved, also on a prefab instance.</summary>
        private static void MarkModified(Object target)
        {
            EditorUtility.SetDirty(target);
            if (PrefabUtility.IsPartOfPrefabInstance(target)) PrefabUtility.RecordPrefabInstancePropertyModifications(target);
        }
    }
}
