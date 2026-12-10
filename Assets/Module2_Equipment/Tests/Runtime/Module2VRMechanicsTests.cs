using System.Collections;
using NUnit.Framework;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Locomotion;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Movement;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Teleportation;
using UnityEngine.XR.Interaction.Toolkit.Locomotion.Turning;

namespace VRScienceLab.Module2.Tests
{
    /// <summary>
    /// PlayMode tests for the four VR mechanics of the module: locomotion, teleportation, grab and
    /// socket. Every test loads the generated laboratory scene, so run
    /// VR Science Lab > Module 2 > Build Lab Scene first.
    /// </summary>
    public class Module2VRMechanicsTests
    {
        private const string LabScenePath = "Assets/Module2_Equipment/Scenes/Module2_Lab.unity";

        // Interaction layer 31 ("Teleport") is the one the Starter Assets Teleport Interactor selects.
        private const int TeleportLayerMask = 1 << 31;
        private const int DefaultLayerMask = 1;

        private static IEnumerator LoadLabScene()
        {
            if (SceneUtility.GetBuildIndexByScenePath(LabScenePath) < 0)
            {
                Assert.Ignore("The lab scene is not in the build settings. Run VR Science Lab > Module 2 > Build Lab Scene first.");
            }

            SceneManager.LoadScene(LabScenePath, LoadSceneMode.Single);
            yield return null;
            yield return null;
        }

        private static Vector3 Flat(Vector3 vector)
        {
            vector.y = 0f;
            return vector;
        }

        private static bool HasSolidCollider(Component root)
        {
            foreach (Collider collider in root.GetComponentsInChildren<Collider>(true))
            {
                if (!collider.isTrigger) return true;
            }

            return false;
        }

        // ---------------------------------------------------------------- Teleportation

        [UnityTest]
        public IEnumerator LabScene_FloorIsATeleportationArea()
        {
            yield return LoadLabScene();

            TeleportationArea[] areas = Object.FindObjectsByType<TeleportationArea>(FindObjectsSortMode.None);
            Assert.GreaterOrEqual(areas.Length, 1, "The scene has no TeleportationArea: the user cannot teleport.");

            TeleportationArea floor = null;
            foreach (TeleportationArea area in areas)
            {
                Assert.AreNotEqual(0, (int)area.interactionLayers, $"TeleportationArea '{area.name}' has no interaction layer, so no interactor can select it.");
                if (area.name == "Floor") floor = area;
            }

            Assert.IsNotNull(floor, "The laboratory floor is not a teleportation area.");
            Assert.AreEqual(TeleportLayerMask, (int)floor.interactionLayers, "The floor must be on interaction layer 31 (Teleport) only, the layer of the Teleport Interactor.");
            Assert.IsNotNull(floor.GetComponent<Collider>(), "The floor needs a collider for the teleport ray.");
            Assert.IsFalse(floor.GetComponent<Collider>().isTrigger, "The teleport ray ignores triggers: the floor collider must be solid.");
            Assert.IsNotNull(floor.teleportationProvider, "The floor is not connected to a TeleportationProvider.");
        }

        [UnityTest]
        public IEnumerator LabScene_HasThreeTeleportationAnchorsFacingTheEquipment()
        {
            yield return LoadLabScene();

            TeleportationAnchor[] anchors = Object.FindObjectsByType<TeleportationAnchor>(FindObjectsSortMode.None);
            Assert.AreEqual(3, anchors.Length, "Expected the anchors of the digital scale, the heating station and the storage cabinet.");

            int matched = 0;
            foreach (TeleportationAnchor anchor in anchors)
            {
                Transform equipment = null;
                if (anchor.name.EndsWith("Digital Scale")) equipment = Object.FindFirstObjectByType<DigitalScale>().transform;
                else if (anchor.name.EndsWith("Heating Station")) equipment = Object.FindFirstObjectByType<CombinedHeatingStation>().transform;
                else if (anchor.name.EndsWith("Storage Cabinet")) equipment = Object.FindFirstObjectByType<LaboratoryCabinet>().transform;
                Assert.IsNotNull(equipment, $"Anchor '{anchor.name}' does not belong to a known piece of equipment.");
                matched++;

                Assert.AreEqual(TeleportLayerMask, (int)anchor.interactionLayers, $"{anchor.name}: wrong interaction layer.");
                Assert.IsNotNull(anchor.teleportationProvider, $"{anchor.name}: not connected to a TeleportationProvider.");
                Assert.AreEqual(MatchOrientation.TargetUpAndForward, anchor.matchOrientation, $"{anchor.name}: the anchor must turn the user toward the equipment.");
                Assert.IsTrue(HasSolidCollider(anchor), $"{anchor.name}: no solid collider for the teleport ray.");

                Transform arrival = anchor.teleportAnchorTransform;
                Assert.IsNotNull(arrival, $"{anchor.name}: no arrival transform.");
                Assert.AreEqual(0.0, arrival.position.y, 0.001, $"{anchor.name}: the arrival point must lie on the floor.");

                Vector3 toEquipment = Flat(equipment.position - arrival.position);
                Assert.Greater(toEquipment.magnitude, 0.5f, $"{anchor.name}: the user would arrive inside the equipment.");
                Assert.Less(toEquipment.magnitude, 1.5f, $"{anchor.name}: the user would arrive too far from the equipment.");
                Assert.Greater(Vector3.Dot(Flat(arrival.forward).normalized, toEquipment.normalized), 0.99f, $"{anchor.name}: the arrival direction does not face the equipment.");
            }

            Assert.AreEqual(3, matched);
        }

        [UnityTest]
        public IEnumerator LabScene_TeleportingToAnAnchorMovesAndTurnsTheUser()
        {
            yield return LoadLabScene();

            var origin = Object.FindFirstObjectByType<XROrigin>();
            Assert.IsNotNull(origin, "The scene has no XR Origin.");
            Assert.IsNotNull(origin.Camera, "The XR Origin has no camera.");

            TeleportationAnchor target = null;
            foreach (TeleportationAnchor anchor in Object.FindObjectsByType<TeleportationAnchor>(FindObjectsSortMode.None))
            {
                if (anchor.name.EndsWith("Storage Cabinet")) target = anchor;
            }

            Assert.IsNotNull(target, "The storage cabinet has no teleportation anchor.");
            Transform arrival = target.teleportAnchorTransform;
            Transform camera = origin.Camera.transform;
            Assert.Greater(Flat(camera.position - arrival.position).magnitude, 1f, "The user already stands on the anchor.");

            // The same call the Teleport Interactor ends with; the provider moves the XR Origin on a later frame.
            target.RequestTeleport();
            for (int frame = 0; frame < 120 && Flat(camera.position - arrival.position).magnitude > 0.05f; frame++)
            {
                yield return null;
            }

            Assert.Less(Flat(camera.position - arrival.position).magnitude, 0.05f, "The user was not moved to the anchor.");
            Assert.Greater(Vector3.Dot(Flat(camera.forward).normalized, Flat(arrival.forward).normalized), 0.99f, "The user does not face the storage cabinet after the teleport.");
        }

        // ---------------------------------------------------------------- Locomotion

        [UnityTest]
        public IEnumerator LabScene_RigHasMoveTurnTeleportProvidersAndACharacterController()
        {
            yield return LoadLabScene();

            var origin = Object.FindFirstObjectByType<XROrigin>();
            Assert.IsNotNull(origin, "The scene has no XR Origin.");

            var mediator = origin.GetComponentInChildren<LocomotionMediator>(true);
            Assert.IsNotNull(mediator, "The rig has no LocomotionMediator.");
            Assert.IsNotNull(mediator.GetComponent<XRBodyTransformer>(), "The LocomotionMediator has no XRBodyTransformer.");

            var move = origin.GetComponentInChildren<ContinuousMoveProvider>(true);
            Assert.IsNotNull(move, "The rig has no ContinuousMoveProvider (continuous locomotion).");
            Assert.IsTrue(move.isActiveAndEnabled, "The ContinuousMoveProvider is disabled.");
            Assert.IsNotNull(move.mediator, "The ContinuousMoveProvider is not connected to a LocomotionMediator.");
            Assert.Greater(move.moveSpeed, 0f, "The move speed is zero.");

            LocomotionProvider turn = origin.GetComponentInChildren<SnapTurnProvider>(true);
            if (turn == null) turn = origin.GetComponentInChildren<ContinuousTurnProvider>(true);
            Assert.IsNotNull(turn, "The rig has neither a SnapTurnProvider nor a ContinuousTurnProvider.");
            Assert.IsNotNull(turn.mediator, "The turn provider is not connected to a LocomotionMediator.");

            var teleportation = origin.GetComponentInChildren<TeleportationProvider>(true);
            Assert.IsNotNull(teleportation, "The rig has no TeleportationProvider.");
            Assert.IsTrue(teleportation.isActiveAndEnabled, "The TeleportationProvider is disabled.");
            Assert.IsNotNull(teleportation.mediator, "The TeleportationProvider is not connected to a LocomotionMediator.");

            GameObject body = origin.Origin != null ? origin.Origin : origin.gameObject;
            Assert.IsNotNull(body.GetComponent<CharacterController>(), "The XR Origin has no CharacterController: the user would walk through walls and benches.");
        }

        // ---------------------------------------------------------------- Socket

        [UnityTest]
        public IEnumerator LabScene_RackHasSixWideSocketsAndTheBenchStandIsReady()
        {
            yield return LoadLabScene();

            var rack = Object.FindFirstObjectByType<TestTubeRack>();
            Assert.IsNotNull(rack, "The test tube rack is missing.");
            Assert.AreEqual(6, rack.Capacity, "The rack must have six sockets.");
            for (int i = 0; i < rack.Capacity; i++)
            {
                LabwareSocket slot = rack.GetSlot(i);
                Assert.IsNotNull(slot, $"Rack socket {i + 1} is missing.");
                var trigger = slot.GetComponent<SphereCollider>();
                Assert.IsNotNull(trigger, $"Rack socket {i + 1} has no trigger collider.");
                Assert.IsTrue(trigger.isTrigger, $"The collider of rack socket {i + 1} must be a trigger.");
                Assert.GreaterOrEqual(trigger.radius, 0.03f, $"Rack socket {i + 1} is too small to hit comfortably.");
                Assert.IsNotNull(slot.attachTransform, $"Rack socket {i + 1} has no attach transform.");
            }

            // The rack is grabbed by its body, never by the trigger of a hole.
            var rackGrab = rack.GetComponent<XRGrabInteractable>();
            Assert.IsNotNull(rackGrab, "The rack is not grabbable.");
            Assert.Greater(rackGrab.colliders.Count, 0, "The rack has no grab collider.");
            foreach (Collider collider in rackGrab.colliders)
            {
                Assert.IsFalse(collider.isTrigger, "A socket trigger is listed among the rack's grab colliders.");
            }

            Assert.AreEqual(5, rack.OccupiedCount, "Five tubes start in the rack; the sixth hole is free.");

            // Second set of sockets on the workbench, usable without opening the cabinet.
            GameObject stand = GameObject.Find("Bench Tube Stand");
            Assert.IsNotNull(stand, "The bench tube stand is missing.");
            LabwareSocket[] standSockets = stand.GetComponentsInChildren<LabwareSocket>();
            Assert.AreEqual(2, standSockets.Length, "The bench tube stand must have two sockets.");

            int occupied = 0;
            foreach (LabwareSocket socket in standSockets)
            {
                var trigger = socket.GetComponent<SphereCollider>();
                Assert.IsNotNull(trigger, "A stand socket has no trigger collider.");
                Assert.IsTrue(trigger.isTrigger);
                Assert.GreaterOrEqual(trigger.radius, 0.03f);
                Assert.AreEqual(LabwareKind.TestTube, socket.AcceptedKind);
                if (socket.IsOccupied) occupied++;
            }

            Assert.AreEqual(1, occupied, "One tube starts in the stand and one hole is free.");
            Assert.AreEqual(8, Object.FindObjectsByType<LabwareSocket>(FindObjectsSortMode.None).Length, "Six rack sockets and two stand sockets.");
        }

        // ---------------------------------------------------------------- Grab

        [UnityTest]
        public IEnumerator LabScene_EveryGrabbableHasARigidbodyAColliderAndTheHandLayer()
        {
            yield return LoadLabScene();

            XRGrabInteractable[] grabbables = Object.FindObjectsByType<XRGrabInteractable>(FindObjectsSortMode.None);
            Assert.GreaterOrEqual(grabbables.Length, 28, "Samples, weights, the ball, the cabinet labware and the bench tube are grabbable.");

            foreach (XRGrabInteractable grabbable in grabbables)
            {
                Assert.IsNotNull(grabbable.GetComponent<Rigidbody>(), $"'{grabbable.name}' has no Rigidbody.");
                Assert.IsTrue(HasSolidCollider(grabbable), $"'{grabbable.name}' has no solid collider, so no hand can reach it.");
                Assert.AreNotEqual(0, (int)grabbable.interactionLayers & DefaultLayerMask, $"'{grabbable.name}' is not on the Default interaction layer the hand interactors select.");
                Assert.AreEqual(0, (int)grabbable.interactionLayers & TeleportLayerMask, $"'{grabbable.name}' is on the Teleport layer: the teleport ray would select it.");
            }
        }
    }
}
