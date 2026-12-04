using System;

namespace BuddhaEngine.BrutalLegend;

/// <summary>
/// Driver hand-on-wheel/handlebar IK, foot-on-pedal/footpeg IK, forward driving tilt, and
/// cornering sway for <see cref="BrutalVehicle"/>, modeled on Sandbox's <c>FourWheelVehicle.IK.cs</c>.
/// </summary>
public sealed partial class BrutalVehicle
{
	const string LeftHandIk = "hand_left";
	const string RightHandIk = "hand_right";
	const string LeftFootIk = "foot_left";
	const string RightFootIk = "foot_right";

	PlayerController _ikDriver;
	SkinnedModelRenderer _ikRenderer;
	bool? _prevHideBodyInFp;
	bool _prevShowArmsInFp;
	bool _prevUseFpAnim;
	float _sway;
	float _swayVelocity;
	float _lastYaw;
	bool _hasLastYaw;

	void UpdateDriverSway()
	{
		var occupant = Seat.IsValid() ? Seat.GetOccupant() : null;
		var renderer = occupant.IsValid() ? occupant.Renderer : null;

		if ( !occupant.IsValid() || !renderer.IsValid() )
		{
			ReleaseDriverIk();
			return;
		}

		if ( renderer != _ikRenderer )
		{
			ReleaseDriverIk();
			_ikDriver = occupant;
			_ikRenderer = renderer;

			if ( !occupant.IsProxy )
			{
				_prevHideBodyInFp = occupant.HideBodyInFirstPerson;
				_prevShowArmsInFp = occupant.ShowArmsInFirstPerson;
				_prevUseFpAnim = occupant.UseFirstPersonAnimation;
			}
		}

		// Keep the local driver's body and arms visible in first person so hands on the wheel/bars and feet on pedals show.
		if ( !occupant.IsProxy )
		{
			occupant.HideBodyInFirstPerson = false;
			occupant.ShowArmsInFirstPerson = true;
			occupant.UseFirstPersonAnimation = false;
		}

		float dt = MathF.Min( Time.Delta, 0.05f );
		float yaw = WorldRotation.Angles().yaw;
		float yawRate = 0f;
		if ( _hasLastYaw && dt > 0.0001f )
			yawRate = MathX.DeltaDegrees( _lastYaw, yaw ).DegreeToRadian() / dt;

		_lastYaw = yaw;
		_hasLastYaw = true;

		float lateral = ForwardSpeed * yawRate;
		float targetSway = 9f * Math.Clamp( lateral / 650f, -1f, 1f );
		_swayVelocity += ((targetSway - _sway) * 55f - _swayVelocity * 7f) * dt;
		_sway = Math.Clamp( _sway + _swayVelocity * dt, -14f, 14f );
	}

	internal void ApplyDriverPose()
	{
		if ( !_ikRenderer.IsValid() || !_ikDriver.IsValid() || !Seat.IsValid() )
			return;

		var body = _ikRenderer.GameObject;
		if ( body != _ikDriver.GameObject )
		{
			var root = _ikDriver.WorldTransform;
			// Tilt about the driver's seated pelvis (~29" above SeatPosition at SitHeight = 0.5).
			var pivot = Seat.WorldPosition + WorldRotation.Up * 29f;
			float forwardTilt = _def?.DriverTilt ?? (_def?.IsTwoWheeler == true ? 14f : 10f);
			var tilt = Rotation.FromAxis( WorldRotation.Forward, _sway ) * Rotation.FromAxis( WorldRotation.Left, forwardTilt );
			body.WorldTransform = new global::Transform( pivot + tilt * (root.Position - pivot), tilt * root.Rotation, body.WorldScale );
		}

		SetDriverHandIk( _ikRenderer );
		SetDriverFootIk( _ikRenderer );
	}

	void SetDriverHandIk( SkinnedModelRenderer renderer )
	{
		var seatTx = Seat.WorldTransform;
		global::Transform leftWorld;
		global::Transform rightWorld;

		if ( _steeringWheelBone >= 0 && Renderer.IsValid() && Renderer.GetBoneObject( _steeringWheelBone ) is { } swObj && swObj.IsValid() )
		{
			// Place hands on the 9-o'clock and 3-o'clock rim of the rotating steering wheel.
			var rimOffset = (_def?.HandTargetOffset ?? Vector3.Zero) * _scale;
			var wheelCenter = swObj.WorldPosition + WorldRotation * rimOffset;
			var wheelSpin = Rotation.FromAxis( WorldRotation.Backward, -SteerAngle * 3.2f ) * WorldRotation;
			float rimRadius = (_def is { HandHalfWidth: > 0.1f } ? _def.HandHalfWidth : 7.5f) * _scale;

			var leftPos = wheelCenter + wheelSpin.Left * rimRadius;
			var rightPos = wheelCenter + wheelSpin.Right * rimRadius;

			var leftRot = wheelSpin * new Angles( 0f, 0f, -90f ).ToRotation();
			var rightRot = wheelSpin * new Angles( 0f, 0f, -90f ).ToRotation();

			leftWorld = new global::Transform( leftPos, leftRot );
			rightWorld = new global::Transform( rightPos, rightRot );
		}
		else
		{
			// Bikes, trikes, and chariots without a steering wheel bone: grip handlebars turning with SteerAngle.
			var rawHandOffset = _def is { HandTargetOffset.LengthSquared: > 0.1f }
				? _def.HandTargetOffset
				: new Vector3( 22f, 0f, 46f );
			// Scale horizontal/vertical reach from the pelvis (z = 29") so grips stay aligned with the scaled vehicle.
			var handOffset = new Vector3(
				rawHandOffset.x * _scale,
				rawHandOffset.y * _scale,
				29f + (rawHandOffset.z - 29f) * _scale );
			float halfWidth = (_def is { HandHalfWidth: > 0.1f }
				? _def.HandHalfWidth
				: (_def?.IsTwoWheeler == true ? 14f : 13f)) * _scale;

			var restCenter = seatTx.PointToWorld( handOffset );
			var restLeft = restCenter + WorldRotation.Left * halfWidth;
			var restRight = restCenter + WorldRotation.Right * halfWidth;

			var worldAxis = _handlebarBone >= 0 ? WorldRotation * _handlebarAxis : WorldRotation.Up;
			var steerTurn = Rotation.FromAxis( worldAxis, SteerAngle );
			var barRot = steerTurn * WorldRotation;

			// If the rig has a real Handlebars bone, pivot the grips around its steering head so the hands stay glued to the bars.
			var pivot = _handlebarBone >= 0 && Renderer.IsValid() && Renderer.GetBoneObject( _handlebarBone ) is { } hbObj && hbObj.IsValid()
				? hbObj.WorldPosition
				: restCenter;

			var leftPos = pivot + steerTurn * (restLeft - pivot);
			var rightPos = pivot + steerTurn * (restRight - pivot);

			// Citizen hand_L has palm-down at Roll ~180°; hand_R is mirrored (palm-down at Roll ~0°).
			// Pitch wrists slightly upward on high handlebars so forearms stay straight instead of drooping.
			// On handlebar bikes/trikes, twisting the throttle rolls the right wrist back toward the rider.
			float wristPitch = handOffset.z > 48f ? -25f : 10f;
			float throttleTwist = _handlebarBone >= 0 ? -Math.Clamp( ThrottleAmount, 0f, 1f ) * 28f : 0f;
			var leftRot = barRot * new Angles( wristPitch, -12f, 180f ).ToRotation();
			var rightRot = barRot * new Angles( wristPitch + throttleTwist, 12f, 0f ).ToRotation();

			leftWorld = new global::Transform( leftPos, leftRot );
			rightWorld = new global::Transform( rightPos, rightRot );
		}

		SetIkTarget( renderer, LeftHandIk, leftWorld );
		SetIkTarget( renderer, RightHandIk, rightWorld );
	}

	void SetDriverFootIk( SkinnedModelRenderer renderer )
	{
		var seatTx = Seat.WorldTransform;
		bool bike = _def?.IsTwoWheeler == true;

		// Left foot on footrest/clutch; right foot on gas pedal (tips forward with throttle).
		var rawFootCenter = _def is { FootTargetOffset.LengthSquared: > 0.1f }
			? _def.FootTargetOffset
			: new Vector3( bike ? 22f : 25f, 0f, bike ? 12f : 10f );
		var footCenter = new Vector3(
			rawFootCenter.x * _scale,
			rawFootCenter.y * _scale,
			29f + (rawFootCenter.z - 29f) * _scale );
		float footSide = (_def is { FootHalfWidth: > 0.1f }
			? _def.FootHalfWidth
			: (bike ? 13f : 6.8f)) * _scale;

		// Citizen ankle_L / ankle_R rest with Roll ~+90° and Pitch ~+28° for flat soles pointing forward.
		// Handlebar vehicles (bikes/trikes) keep both feet planted on footpegs; cars press the gas pedal.
		var leftPos = seatTx.PointToWorld( footCenter + new Vector3( 0f, footSide, 0f ) );
		var leftRot = WorldRotation * new Angles( 28f, 0f, 90f ).ToRotation();

		float pedalPress = _handlebarBone >= 0 ? 0f : Math.Clamp( ThrottleAmount, 0f, 1f );
		var rightBasePos = seatTx.PointToWorld( footCenter + new Vector3( pedalPress * 1.6f, -footSide, -pedalPress * 0.8f ) );
		var rightRot = WorldRotation * new Angles( 28f + pedalPress * 22f, 0f, 90f ).ToRotation();

		SetIkTarget( renderer, LeftFootIk, new global::Transform( leftPos, leftRot ) );
		SetIkTarget( renderer, RightFootIk, new global::Transform( rightBasePos, rightRot ) );
	}

	static void SetIkTarget( SkinnedModelRenderer renderer, string ik, global::Transform world )
	{
		renderer.Animation.Parameters.TrySet( $"ik.{ik}", renderer.WorldTransform.ToLocal( world ) );
		renderer.Animation.Parameters.TrySet( $"ik.{ik}.enabled", true );
	}

	static void ClearIkTarget( SkinnedModelRenderer renderer, string ik )
	{
		renderer.Animation.Parameters.TrySet( $"ik.{ik}.enabled", false );
	}

	void ReleaseDriverIk()
	{
		if ( _ikRenderer.IsValid() )
		{
			ClearIkTarget( _ikRenderer, LeftHandIk );
			ClearIkTarget( _ikRenderer, RightHandIk );
			ClearIkTarget( _ikRenderer, LeftFootIk );
			ClearIkTarget( _ikRenderer, RightFootIk );

			if ( _ikDriver.IsValid() && _ikRenderer.GameObject != _ikDriver.GameObject )
			{
				_ikRenderer.GameObject.LocalPosition = Vector3.Zero;
				_ikRenderer.GameObject.LocalRotation = Rotation.Identity;
			}
		}

		if ( _ikDriver.IsValid() && _prevHideBodyInFp is { } prevHide )
		{
			_ikDriver.HideBodyInFirstPerson = prevHide;
			_ikDriver.ShowArmsInFirstPerson = _prevShowArmsInFp;
			_ikDriver.UseFirstPersonAnimation = _prevUseFpAnim;
			_prevHideBodyInFp = null;
		}

		_ikDriver = null;
		_ikRenderer = null;
		_sway = 0f;
		_swayVelocity = 0f;
		_hasLastYaw = false;
	}
}

/// <summary>
/// Applies seated driver body lean and hand/foot IK after <see cref="PlayerController"/> updates
/// and right before bone animation evaluates.
/// </summary>
public sealed class BrutalVehicleDriverPoseSystem : GameObjectSystem<BrutalVehicleDriverPoseSystem>
{
	readonly List<BrutalVehicle> _vehicles = [];

	public BrutalVehicleDriverPoseSystem( Scene scene ) : base( scene )
	{
		Listen( Stage.UpdateBones, -1000, PoseDrivers, "PoseBrutalVehicleDrivers" );
	}

	void PoseDrivers()
	{
		_vehicles.Clear();
		Scene.GetAll( _vehicles );

		foreach ( var v in _vehicles )
			v.ApplyDriverPose();
	}
}
