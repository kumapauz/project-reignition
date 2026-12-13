using Godot;
using Project.Core;

namespace Project.Gameplay;

public partial class GrindState : PlayerState
{
	[Export] private PlayerState jumpState;
	[Export] private PlayerState grindstepState;
	[Export] private PlayerState fallState;

	public GrindRail ActiveGrindRail { get; set; }
	/// <summary> Stores the previous grind rail to prevent grind step bonuses from stepping onto the same rail. </summary>
	public GrindRail PreviousGrindRail { get; set; }
	private bool isAttemptingGrindStep;

	/// <summary> How "magnetic" the rail is. Early 3D Sonic games had a habit of putting this too low. </summary>
	private readonly float GrindrailSnapping = 1.0f;
	/// <summary> Rail snapping is more generous when performing a grind step. </summary>
	private readonly float GrindstepRailSnapping = 1.4f;
	/// <summary> Basic measure for attaching at the end of the rail. </summary>
	private float RailFudgeFactor => Player.Stats.GrindSettings.Speed * PhysicsManager.physicsDelta;

	private readonly string JumpAction = "action_jump";
	private readonly string ShuffleAction = "action_shuffle";
	private readonly string GrindStepAction = "action_grindstep";

	private readonly float GrindAchievementRequirement = 30000;
	private readonly StringName GrindAchievementName = "grind performer";

	public override void EnterState()
	{
		currentCharge = 0;
		fallbackShuffleTimer = 0;
		fallbackOffsetTimer = FallbackInputWindow * 0.5f;
		canBufferPerfectShuffle = true;
		CheckGrindStep();

		ActiveGrindRail.Activate();
		if (!ActiveGrindRail.IsStepBonusDisabled && Player.IsGrindstepping && ActiveGrindRail != PreviousGrindRail)
		{
			ActiveGrindRail.IsStepBonusDisabled = true;
			BonusManager.instance.QueueBonus(new(BonusType.Grindstep));
		}

		Player.AllowLandingGrind = false;
		Player.IsBounceJumping = false;
		Player.CanDoubleJump = true;
		Player.CanAirBoost = true;
		Player.IsGrindstepping = false;
		Player.IsGrinding = true;
		Player.CanAirBoost = true;

		float positionSmoothing = .2f;
		float smoothFactor = RailFudgeFactor * 5f;
		if (ActiveGrindRail.PathFollower.Progress >= ActiveGrindRail.RailLength - smoothFactor) // Calculate smoothing when activating at the end of the rail
		{
			float progressFactor = Mathf.Abs(ActiveGrindRail.PathFollower.Progress - ActiveGrindRail.RailLength);
			positionSmoothing = Mathf.SmoothStep(0f, positionSmoothing, Mathf.Clamp(progressFactor / smoothFactor, 0f, 1f));
		}

		Player.IsMovingBackward = false;
		Player.AllowLandingSkills = false;
		Player.IsOnGround = true;
		Player.VerticalSpeed = 0f;

		float targetMoveSpeed = Player.Stats.GrindSettings.Speed + Player.Stats.CalculateBonusGrindSpeed();
		Player.MoveSpeed = Mathf.Max(targetMoveSpeed, Player.MoveSpeed);

		Player.StartExternal(null, ActiveGrindRail.PathFollower, positionSmoothing);
		Player.Skills.IsSpeedBreakEnabled = false;
		Player.Animator.StartBalancing();
		Player.Animator.ExternalAngle = 0; // Reset rotation
		Player.Animator.SnapRotation(Player.Animator.ExternalAngle);

		// Reset FX
		Player.Effect.StartGrindFX(true);
		Player.Lockon.IsMonitoring = false;

		HeadsUpDisplay.Instance.SetPrompt(ShuffleAction, 0);
		HeadsUpDisplay.Instance.SetPrompt(isAttemptingGrindStep ? GrindStepAction : JumpAction, 1);
		HeadsUpDisplay.Instance.ShowPrompts();

		ProcessPhysics();
	}

	public override void ExitState()
	{
		Player.IsOnGround = false; // Disconnect from the ground
		Player.IsGrinding = false;
		Player.StopExternal();

		// Preserve speed
		float launchSpeed = Player.MoveSpeed;
		float launchAngle = ActiveGrindRail.PathFollower.Up().AngleTo(Vector3.Up) * Mathf.Sign(ActiveGrindRail.PathFollower.Up().Y);
		Player.MoveSpeed = Mathf.Cos(launchAngle) * launchSpeed;
		Player.VerticalSpeed = Mathf.Sin(launchAngle) * -launchSpeed;

		Player.Skills.IsSpeedBreakEnabled = true;

		if (!Player.IsGrindstepping) // Smoother transition to falling animation
		{
			Player.Animator.ResetState(.2f);
			HeadsUpDisplay.Instance.HidePrompts();			
		}
		Player.Animator.SnapRotation(Player.MovementAngle);
		Player.Animator.IsFallTransitionEnabled = true;
		Player.Effect.StopGrindFX();

		ActiveGrindRail.Deactivate();
		Player.UnregisterGrindrail(ActiveGrindRail);
	}

	public override PlayerState ProcessPhysics()
	{
		float movementDelta = ProcessMovement();
		CheckGrindStep(true);
		UpdateCharge();

		bool isSideShakeRegistered = Player.Controller.IsSideFlickRegistered();
		if (Player.Controller.IsJumpBufferActive || isSideShakeRegistered)
		{
			if (isSideShakeRegistered)
			{
				isAttemptingGrindStep = true;
				Player.Controller.ProcessGyroMovement(true); // Snap input to gyro direction
			}

			return ProcessJump();
		}

		if (Player.Controller.IsStepBufferActive)
		{
			// Start a grind step from the shoulder buttons. Buffer is reset during GrindStepState
			Player.IsGrindstepping = true;
			return grindstepState;
		}

		bool isGrindCompleted = Mathf.IsEqualApprox(ActiveGrindRail.PathFollower.ProgressRatio, 1);
		if (isGrindCompleted || movementDelta <= 0) // Disconnect from the rail
		{
			if (movementDelta <= 0) // Prevent snapping to the current grindrail again
			{
				ActiveGrindRail.IsIgnoringPlayer = true;
				Player.GlobalPosition += Vector3.Down * 0.05f;
			}

			return fallState;
		}

		SaveManager.SharedData.GrindDistance = Mathf.MoveToward(SaveManager.SharedData.GrindDistance, float.MaxValue,
			Player.MoveSpeed * PhysicsManager.physicsDelta);
		if (SaveManager.SharedData.RunDistance >= GrindAchievementRequirement)
			AchievementManager.Instance.UnlockAchievement(GrindAchievementName);

		return null;
	}

	private void CheckGrindStep(bool allowRedrawing = false)
	{
		bool wasAttemptingGrindStep = isAttemptingGrindStep;
		// Check if the player is holding a direction parallel to rail and start a grindstep
		float targetInputAngle = Player.Controller.GetTargetInputAngle();
		if (Player.Controller.IsStrafeModeActive)
			isAttemptingGrindStep = Mathf.Abs(Player.Controller.InputHorizontal) > 0.5f;
		else
		{
			isAttemptingGrindStep = !Mathf.IsZeroApprox(Player.Controller.GetInputStrength()) &&
				!Mathf.IsZeroApprox(Player.Controller.InputHorizontal) &&
				(Player.Controller.IsHoldingDirection(targetInputAngle, Player.MovementAngle + (Mathf.Pi * .5f)) ||
				Player.Controller.IsHoldingDirection(targetInputAngle, Player.MovementAngle - (Mathf.Pi * .5f)));
		}

		if (allowRedrawing && wasAttemptingGrindStep != isAttemptingGrindStep)
		{
			HeadsUpDisplay.Instance.SetPrompt(isAttemptingGrindStep ? GrindStepAction : JumpAction, 1);
			HeadsUpDisplay.Instance.ShowPrompts();
		}
	}

	private float ProcessMovement()
	{
		// Check wall
		float movementDelta = Player.MoveSpeed * PhysicsManager.physicsDelta;
		if (!Player.ExternalVelocity.IsZeroApprox())
		{
			float externalDotProduct = ActiveGrindRail.PathFollower.Forward().Dot(Player.ExternalVelocity.Normalized());
			movementDelta += Player.ExternalVelocity.Length() * externalDotProduct * PhysicsManager.physicsDelta;
		}

		RaycastHit hit = CheckWall(movementDelta);
		if (hit && hit.collidedObject is StaticBody3D) // Stop player when colliding with a static body
		{
			movementDelta = 0; // Limit movement distance
			Player.MoveSpeed = 0f;
			Player.StrafeSpeed = 0;
		}
		else // No walls, Check for crushers
		{
			Player.CheckCeiling();
		}

		ActiveGrindRail.PathFollower.Progress += movementDelta;
		ActiveGrindRail.PathFollower.ProgressRatio = Mathf.Clamp(ActiveGrindRail.PathFollower.ProgressRatio, 0.0f, 1.0f);
		Player.UpdateExternalControl(true);
		Player.Animator.UpdateBalanceSpeed(Player.Stats.GrindSettings.GetSpeedRatioClamped(Player.MoveSpeed));

		ActiveGrindRail.UpdateInvisibleRailPosition();

		Player.UpDirection = ActiveGrindRail.PathFollower.Up();
		Player.MovementAngle = ExtensionMethods.CalculateForwardAngle(ActiveGrindRail.PathFollower.Forward(), ActiveGrindRail.PathFollower.Up());
		Player.Animator.SnapRotation(Player.MovementAngle);
		return movementDelta;
	}

	public bool IsRailActivationValid(GrindRail grindRail)
	{
		if (!StageSettings.Instance.IsLevelIngame) // Not in-game
			return false;

		if (grindRail.IsIgnoringPlayer)
			return false;

		if (ActiveGrindRail == grindRail) // Already grinding on the target rail
			return false;

		if (Player.IsTeleporting || Player.IsLightDashing)
			return false;

		if (Player.VerticalSpeed > 0f) // Player can't snap to grind rails when moving upwards
			return false;

		// Resync Grindrail's PathFollower
		Vector3 delta = grindRail.Rail.GlobalTransform.Basis.Inverse() * (Player.GlobalPosition - grindRail.Rail.GlobalPosition);
		grindRail.PathFollower.Progress = grindRail.Rail.Curve.GetClosestOffset(delta);

		// Ignore rails when the player is too close to the end
		if (grindRail.PathFollower.Progress >= grindRail.Rail.Curve.GetBakedLength() - RailFudgeFactor)
			return false;

		// Ignore grinds that would immediately put the player into a wall
		if (CheckWall(Player.Stats.GrindSettings.Speed * PhysicsManager.physicsDelta, grindRail))
			return false;

		delta = grindRail.PathFollower.GlobalTransform.Basis.Inverse() * (Player.GlobalPosition - grindRail.PathFollower.GlobalPosition);
		delta.Y -= Player.VerticalSpeed * PhysicsManager.physicsDelta;
		if (delta.Y < 0.01f && Player.IsOnGround && !Player.AllowLandingGrind && ActiveGrindRail == null)
			return false;

		// Prevent absurd jumps in height when already on a grind rail
		if (Mathf.Abs(delta.Y) > .2f && Player.IsGrinding)
			return false;

		// Horizontal validation
		if (Mathf.Abs(delta.X) > GrindrailSnapping &&
			!(Player.IsGrindstepping && Mathf.Abs(delta.X) > GrindstepRailSnapping))
		{
			return false;
		}

		return true;
	}

	private PlayerState ProcessJump()
	{
		Player.Controller.ResetJumpBuffer();
		Player.IsGrindstepping = isAttemptingGrindStep;

		if (Player.IsGrindstepping)
			return grindstepState;

		// Jump normally
		Player.DisableAccelerationJump = true;
		return jumpState;
	}

	/// <summary> Determines whether a button press can be buffered. </summary>
	private bool canBufferPerfectShuffle;
	private float fallbackShuffleTimer;
	private float fallbackOffsetTimer;
	private float currentCharge;
	private readonly float PerfectChargeInputWindow = .3f;
	private readonly float FallbackInputWindow = .2f;
	private readonly float ChargeSpeed = 3.0f;
	private void UpdateCharge()
	{
		bool isCharging = Input.IsActionPressed("button_action") || Input.IsActionPressed("button_attack");
		bool isCharged = Mathf.IsEqualApprox(currentCharge, 1.0f);

		if (isCharging)
		{
			Charge(isCharged);
		}
		else
		{
			Uncharge(isCharged);
			ProcessFallbackShuffle();
		}

		UpdateChargeAnimations(isCharging);
	}

	/// <summary> Adds an alternative fallback to shuffling, because players find the charge method unintuitive. </summary>
	private void ProcessFallbackShuffle()
	{
		fallbackShuffleTimer = Mathf.MoveToward(fallbackShuffleTimer, 0, PhysicsManager.physicsDelta);

		if (!Mathf.IsZeroApprox(fallbackOffsetTimer) && Player.Controller.IsGimmickBufferActive)
		{
			Player.Controller.ResetGimmickBuffer();
			fallbackShuffleTimer = canBufferPerfectShuffle ? FallbackInputWindow : 0;
			canBufferPerfectShuffle = false;
		}

		if (Player.Animator.IsBalanceShuffleActive)
			return;

		fallbackOffsetTimer = Mathf.MoveToward(fallbackOffsetTimer, 0, PhysicsManager.physicsDelta);

		if (!Mathf.IsZeroApprox(fallbackShuffleTimer))
		{
			// Perfect shuffle (Tap Version)
			StartShuffle(true);
			return;
		}

		if (SaveManager.ActiveSkillRing.IsSkillEquipped(SkillKey.GrindUp) &&
			SaveManager.ActiveSkillRing.GetAugmentIndex(SkillKey.GrindUp) == 3 &&
			StageSettings.Instance.CurrentRingCount >= 5)
		{
			// Auto-grind
			StageSettings.Instance.UpdateRingCount(5, StageSettings.MathModeEnum.Subtract, true);
			StartShuffle(true);
			return;
		}

		if (!Mathf.IsZeroApprox(currentCharge))
		{
			// Fail shuffle
			StartShuffle(false);
		}
	}

	private void Charge(bool isCharged)
	{
		currentCharge = Mathf.MoveToward(currentCharge, 1.0f, ChargeSpeed * PhysicsManager.physicsDelta);
		if (Player.Animator.IsBalanceShuffleActive)
		{
			// Prevent fully charging during a grind shuffle
			currentCharge = Mathf.Min(currentCharge, 0.99f);
			return;
		}

		if (!Mathf.IsEqualApprox(currentCharge, 1.0f))
		{
			Player.Effect.StartChargeFX();
			return;
		}

		if (!isCharged)
		{
			// Play fully charged VFX
			Player.Effect.StartFullChargeFX();
		}
	}

	private void Uncharge(bool isCharged)
	{
		if (Mathf.IsZeroApprox(currentCharge))
			return;

		currentCharge = Mathf.MoveToward(currentCharge, 0f, ChargeSpeed * PhysicsManager.physicsDelta);
		Player.Effect.StopChargeFX();

		// Update shuffling
		if (!Player.Animator.IsBalanceShuffleActive && isCharged)
		{
			StartShuffle(true);
			return;
		}
	}

	private void UpdateChargeAnimations(bool isCharging)
	{
		Player.Animator.UpdateBalanceCrouch(isCharging && !Player.Animator.IsBalanceShuffleActive);
		Player.Animator.UpdateBalancing(isCharging ? 0.0f : Player.Animator.CalculateTurnRatio());
		if (!Player.Animator.IsBalanceShuffleActive) // Only slow down when not shuffling
		{
			float speedRatio = Player.Stats.GrindSettings.GetSpeedRatioClamped(Player.MoveSpeed);
			Player.Effect.UpdateGrindFX(speedRatio);
			Player.MoveSpeed = Player.Stats.GrindSettings.UpdateInterpolate(Player.MoveSpeed, isCharging ? 0f : -1f);
		}
	}

	private void StartShuffle(bool isPerfectCharge)
	{
		if (Player.Animator.IsBalanceShuffleActive)
			return;

		currentCharge = 0;
		fallbackShuffleTimer = 0;
		fallbackOffsetTimer = FallbackInputWindow * 0.5f;
		canBufferPerfectShuffle = true;
		Player.Controller.ResetGimmickBuffer();

		Player.MoveSpeed = isPerfectCharge ? Player.Stats.perfectShuffleSpeed : Player.Stats.GrindSettings.Speed;
		Player.MoveSpeed += Player.Stats.CalculateBonusGrindSpeed();
		Player.Effect.StartGrindFX(false);
		Player.Animator.StartGrindShuffle();
		if (isPerfectCharge)
		{
			Player.Effect.PerfectGrindShuffleFX();

			if (!ActiveGrindRail.IsShuffleBonusDisabled)
				BonusManager.instance.QueueBonus(new(BonusType.GrindShuffle));
		}
	}

	private RaycastHit CheckWall(float length, GrindRail rail = null)
	{
		rail ??= ActiveGrindRail;
		length += Player.CollisionSize.X;
		RaycastHit hit = rail.CastRay(rail.PathFollower.GlobalPosition, rail.PathFollower.Forward() * length, Player.CollisionMask);
		DebugManager.DrawRay(rail.PathFollower.GlobalPosition, rail.PathFollower.Forward() * length, hit ? Colors.Red : Colors.White);

		// Block grinding through objects in the given group
		if (hit && hit.collidedObject.IsInGroup("grind wall"))
			return hit;

		return new();
	}
}
