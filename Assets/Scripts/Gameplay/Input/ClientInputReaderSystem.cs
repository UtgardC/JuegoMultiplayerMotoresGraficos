using Unity.Entities;
using Gameplay.Leaderboard;
using Unity.MP_FPS;
using Unity.Mathematics;
using Unity.NetCode;
using Unity.Transforms;
using UnityEngine;

[UpdateInGroup(typeof(GhostInputSystemGroup))]
public partial class ClientInputReaderSystem : SystemBase
{
    private const float k_DodgeDirectionThreshold = 0.6f;
    private const double k_DodgeDoubleTapWindow = 0.28d;

    private float2 _accumulatedLook;

    private bool _forwardPressed;
    private bool _backPressed;
    private bool _leftPressed;
    private bool _rightPressed;
    private double _lastForwardTapTime = double.NegativeInfinity;
    private double _lastBackTapTime = double.NegativeInfinity;
    private double _lastLeftTapTime = double.NegativeInfinity;
    private double _lastRightTapTime = double.NegativeInfinity;

    private Entity _lastKnownPlayerEntity = Entity.Null;

    protected override void OnUpdate()
    {
        if (LeaderboardManager.IsMatchFinishedInWorld(World))
        {
            // Keep sending neutral commands so NetCode remains alive while gameplay is paused.
            foreach (var (input, movementInput) in
                     SystemAPI.Query<RefRW<ClientInput>, RefRW<ClientMovementInput>>())
            {
                input.ValueRW = default;
                movementInput.ValueRW = default;
            }

            ResetDodgeTapState();
            return;
        }

        Entity currentLocalPlayer = Entity.Null;
        float3 playerPosition = float3.zero;

        // 1. Find the local player entity and its position
        foreach (var (transform, ghost, owner, entity) in SystemAPI.Query<
                         RefRO<LocalTransform>,
                         RefRO<PredictedPlayerGhost>,
                         RefRO<GhostOwnerIsLocal>>()
                     .WithEntityAccess())
        {
            currentLocalPlayer = entity;
            playerPosition = transform.ValueRO.Position;
            break; // Found local player, stop searching
        }

        // 2. Check for Respawn (Entity ID changed)
        if (currentLocalPlayer != Entity.Null)
        {
            if (currentLocalPlayer != _lastKnownPlayerEntity)
            {
                float3 directionToOrigin = math.normalizesafe(new float3(0, 0, -12) - playerPosition);

                // Calculate Yaw (rotation around Y axis)
                // atan2(x, z) gives the angle in radians from the forward (Z) axis
                float yawRadians = math.atan2(directionToOrigin.x, directionToOrigin.z);

                // RESET LOOK: Yaw to face center, Pitch to 0 (Horizontal)
                _accumulatedLook = new float2(math.degrees(yawRadians), 0f);
                ResetDodgeTapState();

                // Update tracker so we don't reset again while this character is alive
                _lastKnownPlayerEntity = currentLocalPlayer;
            }
        }
        else
        {
            // Player is dead or not yet spawned.
            // Reset the tracker so the *next* spawn triggers the logic.
            if (_lastKnownPlayerEntity != Entity.Null)
            {
                ResetDodgeTapState();
            }

            _lastKnownPlayerEntity = Entity.Null;
        }

        foreach (var (input, movementInput) in SystemAPI.Query<RefRW<ClientInput>, RefRW<ClientMovementInput>>())
        {
            input.ValueRW = new ClientInput();
            movementInput.ValueRW = new ClientMovementInput();

            var user = InputSystemManager.GetFirstInputUser();

            if (user.valid)
            {
                var controls = (InputSystem_Actions)user.actions;

                var playerInput = new PlayerInput();

                ProcessGameplayInput(controls, ref playerInput);

                // movement
                float2 moveVector = controls.Player.Move.ReadValue<Vector2>();
                playerInput.MoveInput = moveVector;

                float2 dodgeDirection = ReadDodgeDirection(moveVector);
                if (math.lengthsq(dodgeDirection) > 0f)
                {
                    playerInput.DodgeDirection = dodgeDirection;
                    playerInput.SetFlag(PlayerInput.InputFlag.Dodge, true);
                }

                var addedDelta = (float2)controls.Player.LookDelta.ReadValue<Vector2>();

                const float sensitivity = 3.7f;
                var lookDelta = addedDelta * sensitivity;

                // Accumulate the delta to our persistent rotation value
                _accumulatedLook.x += lookDelta.x;
                _accumulatedLook.y -= lookDelta.y; // Pitch is typically inverted

                // Clamp the vertical angle to prevent looking straight up/down and flipping
                _accumulatedLook.y = math.clamp(_accumulatedLook.y, -85f, 85f);

                // Assign the full, accumulated angle to the input struct
                playerInput.LookYawPitchDegrees = _accumulatedLook;

                input.ValueRW.SetInput(0, playerInput);
                movementInput.ValueRW.SetInput(0, playerInput);
            }
            else
            {
                Debug.LogWarning($"[ClientInputReaderSystem] Input user is invalid");
            }
        }
    }

    private void ProcessGameplayInput(in InputSystem_Actions controls, ref PlayerInput playerInput)
    {
        playerInput.SetFlag(PlayerInput.InputFlag.Jump, controls.Player.Jump.triggered);
        playerInput.SetFlag(PlayerInput.InputFlag.Shoot, controls.FPS.ShootSingle.IsPressed());
        playerInput.SetFlag(PlayerInput.InputFlag.Sprint, controls.Player.Sprint.IsPressed());
        playerInput.SetFlag(PlayerInput.InputFlag.Reload, controls.FPS.Reload.triggered);
    }

    private float2 ReadDodgeDirection(in float2 moveInput)
    {
        double now = UnityEngine.Time.unscaledTimeAsDouble;
        float2 dodgeDirection = float2.zero;
        int completedTapCount = 0;

        UpdateDirectionalTap(moveInput.y >= k_DodgeDirectionThreshold, ref _forwardPressed,
            ref _lastForwardTapTime, now, new float2(0f, 1f), ref dodgeDirection, ref completedTapCount);
        UpdateDirectionalTap(moveInput.y <= -k_DodgeDirectionThreshold, ref _backPressed,
            ref _lastBackTapTime, now, new float2(0f, -1f), ref dodgeDirection, ref completedTapCount);
        UpdateDirectionalTap(moveInput.x <= -k_DodgeDirectionThreshold, ref _leftPressed,
            ref _lastLeftTapTime, now, new float2(-1f, 0f), ref dodgeDirection, ref completedTapCount);
        UpdateDirectionalTap(moveInput.x >= k_DodgeDirectionThreshold, ref _rightPressed,
            ref _lastRightTapTime, now, new float2(1f, 0f), ref dodgeDirection, ref completedTapCount);

        // Reject ambiguous frames entirely. A dodge only exists when exactly one
        // cardinal key completes its own double tap.
        return completedTapCount == 1 ? dodgeDirection : float2.zero;
    }

    private static void UpdateDirectionalTap(bool isPressed, ref bool wasPressed, ref double lastTapTime,
        double now, in float2 direction, ref float2 dodgeDirection, ref int completedTapCount)
    {
        if (isPressed && !wasPressed)
        {
            if (now - lastTapTime <= k_DodgeDoubleTapWindow)
            {
                dodgeDirection = direction;
                completedTapCount++;
                lastTapTime = double.NegativeInfinity;
            }
            else
            {
                lastTapTime = now;
            }
        }

        wasPressed = isPressed;
    }

    private void ResetDodgeTapState()
    {
        _forwardPressed = false;
        _backPressed = false;
        _leftPressed = false;
        _rightPressed = false;
        _lastForwardTapTime = double.NegativeInfinity;
        _lastBackTapTime = double.NegativeInfinity;
        _lastLeftTapTime = double.NegativeInfinity;
        _lastRightTapTime = double.NegativeInfinity;
    }
}
