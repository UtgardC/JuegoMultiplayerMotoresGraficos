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
    private const float k_DashDirectionThreshold = 0.6f;
    private const double k_DashInputBufferWindow = 0.10d;

    private float2 _accumulatedLook;

    private bool _dashButtonWasPressed;
    private bool _dashPending;
    private double _dashBufferExpiresAt = double.NegativeInfinity;
    private float2 _pendingDashDirection;

    private Entity _lastKnownPlayerEntity = Entity.Null;

    protected override void OnUpdate()
    {
        bool matchFinished = LeaderboardManager.IsMatchFinishedInWorld(World);
        bool pauseMenuOpen = GameSettings.Instance != null &&
                             GameSettings.Instance.IsPauseMenuOpen;
        if (matchFinished || pauseMenuOpen)
        {
            // Keep the replicated look angle while neutralizing movement and actions.
            // Sending a fully default input would rotate the controller back toward
            // yaw/pitch zero instead of holding the camera still.
            var neutralInput = new PlayerInput
            {
                LookYawPitchDegrees = _accumulatedLook
            };

            foreach (var (input, movementInput) in
                     SystemAPI.Query<RefRW<ClientInput>, RefRW<ClientMovementInput>>())
            {
                input.ValueRW.SetInput(0, neutralInput);
                movementInput.ValueRW.SetInput(0, neutralInput);
            }

            ResetDashInputState();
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
                ResetDashInputState();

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
                ResetDashInputState();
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

                // movement
                float2 moveVector = controls.Player.Move.ReadValue<Vector2>();
                playerInput.MoveInput = moveVector;

                ProcessGameplayInput(controls, ref playerInput);

                if (TryReadDashDirection(controls, moveVector, out float2 dashDirection))
                {
                    playerInput.DashDirection = dashDirection;
                    playerInput.SetFlag(PlayerInput.InputFlag.Dash, true);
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
                ResetDashInputState();
                Debug.LogWarning($"[ClientInputReaderSystem] Input user is invalid");
            }
        }
    }

    private void ProcessGameplayInput(in InputSystem_Actions controls, ref PlayerInput playerInput)
    {
        playerInput.SetFlag(PlayerInput.InputFlag.Jump, controls.Player.Jump.triggered);
        playerInput.SetFlag(PlayerInput.InputFlag.Shoot, controls.FPS.ShootSingle.IsPressed());
        playerInput.SetFlag(PlayerInput.InputFlag.Reload, controls.FPS.Reload.triggered);
    }

    private bool TryReadDashDirection(in InputSystem_Actions controls, in float2 moveInput,
        out float2 dashDirection)
    {
        double now = UnityEngine.Time.unscaledTimeAsDouble;
        bool dashButtonIsPressed = controls.Player.Dash.IsPressed();
        bool dashPressedThisUpdate = dashButtonIsPressed && !_dashButtonWasPressed;
        _dashButtonWasPressed = dashButtonIsPressed;

        if (dashPressedThisUpdate)
        {
            _dashPending = true;
            _dashBufferExpiresAt = now + k_DashInputBufferWindow;
            _pendingDashDirection = float2.zero;
        }

        dashDirection = float2.zero;
        if (!_dashPending)
        {
            return false;
        }

        float2 currentDirection = QuantizeDashDirection(moveInput);
        if (math.lengthsq(currentDirection) > 0f)
        {
            _pendingDashDirection = currentDirection;
        }

        bool hasDiagonalDirection = _pendingDashDirection.x != 0f && _pendingDashDirection.y != 0f;
        if (!hasDiagonalDirection && now < _dashBufferExpiresAt)
        {
            return false;
        }

        _dashPending = false;
        _dashBufferExpiresAt = double.NegativeInfinity;

        if (math.lengthsq(_pendingDashDirection) <= 0f)
        {
            _pendingDashDirection = float2.zero;
            return false;
        }

        dashDirection = math.normalizesafe(_pendingDashDirection);
        _pendingDashDirection = float2.zero;
        return true;
    }

    private static float2 QuantizeDashDirection(in float2 moveInput)
    {
        float x = math.abs(moveInput.x) >= k_DashDirectionThreshold ? math.sign(moveInput.x) : 0f;
        float y = math.abs(moveInput.y) >= k_DashDirectionThreshold ? math.sign(moveInput.y) : 0f;
        return new float2(x, y);
    }

    private void ResetDashInputState()
    {
        _dashButtonWasPressed = false;
        _dashPending = false;
        _dashBufferExpiresAt = double.NegativeInfinity;
        _pendingDashDirection = float2.zero;
    }
}
