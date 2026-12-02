using System;

namespace BrutalLegend;

/// <summary>
/// Drivable Brütal Legend vehicle controller using <see cref="BaseChair"/> for native s&amp;box seating,
/// raycast spring-damper wheel suspension, lateral grip / handbrake drifting, turbo boost,
/// procedural wheel &amp; steering-wheel bone posing, looping FSB4 engine audio, and roadkill impacts.
/// </summary>
[Library( "brutal_vehicle" )]
public sealed class BrutalVehicle : Component, Component.IPressable, Component.ICollisionListener
{
	[Property] public string VehicleId { get; set; }
	[Property] public SkinnedModelRenderer Renderer { get; set; }
	[Property] public BaseChair Seat { get; set; }

	[Sync( SyncFlags.FromHost )] public bool IsEngineOn { get; private set; }
	[Sync( SyncFlags.FromHost )] public float ForwardSpeed { get; private set; }
	[Sync( SyncFlags.FromHost )] public float SteerAngle { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool Boosting { get; private set; }
	[Sync( SyncFlags.FromHost )] public bool Handbraking { get; private set; }
	[Sync( SyncFlags.FromHost )] public float ThrottleAmount { get; private set; }
	[Sync( SyncFlags.FromHost )] public Vector4 WheelCompressions { get; private set; }

	sealed class WheelState
	{
		public int BoneIndex;
		public string BoneName;
		public Vector3 RestPos;
		public Rotation RestRot;
		public Vector3 SpinAxis;
		public bool Steer;
		public bool Drive;
		public float Compression;
		public float VisualCompression;
		public float SpinAngle;
	}

	BrutalVehicleDefinition _def;
	Rigidbody _body;
	readonly List<WheelState> _wheels = [];
	int _steeringWheelBone = -1;
	Vector3 _steeringWheelRestPos;
	Rotation _steeringWheelRestRot;
	bool _wheelsReady;

	float _inputThrottle;
	float _inputSteer;
	bool _inputBoost;
	bool _inputHandbrake;
	float _sentThrottle;
	float _sentSteer;
	bool _sentBoost;
	bool _sentHandbrake;

	SoundHandle _engineSound;
	SoundHandle _boostSound;

	protected override void OnStart()
	{
		base.OnStart();
		_def = BrutalVehicleCatalog.Find( VehicleId );
		_body = GetComponent<Rigidbody>();
		if ( !Renderer.IsValid() )
			Renderer = GetComponentInChildren<SkinnedModelRenderer>();

		InitWheels();

		if ( Networking.IsHost && _body.IsValid() && _def is not null )
		{
			_body.MassOverride = _def.Mass;
			_body.OverrideMassCenter = true;
			_body.MassCenterOverride = new Vector3( 0f, 0f, -10f );
			_body.ResetInertiaTensor();
		}
	}

	protected override void OnDestroy()
	{
		_engineSound?.Stop();
		_boostSound?.Stop();
		base.OnDestroy();
	}

	// Forwarding IPressable on the vehicle body lets players press E anywhere on the car to enter.
	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e )
	{
		if ( !Seat.IsValid() || Seat.IsOccupied )
			return null;

		return new IPressable.Tooltip( $"Drive {_def?.Title ?? GameObject.Name}", "directions_car", null );
	}

	bool IPressable.CanPress( IPressable.Event e ) => Seat.IsValid() && !Seat.IsOccupied;

	bool IPressable.Press( IPressable.Event e ) => Seat.IsValid() && Seat.Press( e );

	void InitWheels()
	{
		_wheels.Clear();
		_wheelsReady = false;

		if ( _def is null || !Renderer.IsValid() || Renderer.Model is null )
			return;

		var model = Renderer.Model;
		if ( !Renderer.CreateBoneObjects )
			Renderer.CreateBoneObjects = true;

		for ( int i = 0; i < _def.WheelBones.Length; i++ )
		{
			var boneName = _def.WheelBones[i];
			var bone = model.Bones.GetBone( boneName );
			if ( bone is null )
				continue;

			var rest = bone.LocalTransform;
			var rot = rest.Rotation;
			// Pick whichever bone axis runs closest to vehicle-left (+Y) so spin always rolls forward.
			var axle = FindLeftAxis( rot );

			_wheels.Add( new WheelState
			{
				BoneIndex = bone.Index,
				BoneName = boneName,
				RestPos = rest.Position,
				RestRot = rot,
				SpinAxis = axle,
				Steer = i < _def.SteerWheels.Length && _def.SteerWheels[i],
				Drive = i < _def.DriveWheels.Length && _def.DriveWheels[i]
			} );
		}

		if ( !string.IsNullOrEmpty( _def.SteeringWheelBone ) && model.Bones.GetBone( _def.SteeringWheelBone ) is { } sw )
		{
			_steeringWheelBone = sw.Index;
			_steeringWheelRestPos = sw.LocalTransform.Position;
			_steeringWheelRestRot = sw.LocalTransform.Rotation;
		}

		_wheelsReady = _wheels.Count > 0;
	}

	static Vector3 FindLeftAxis( Rotation r )
	{
		Vector3 best = r.Forward;
		if ( MathF.Abs( r.Left.y ) > MathF.Abs( best.y ) ) best = r.Left;
		if ( MathF.Abs( r.Up.y ) > MathF.Abs( best.y ) ) best = r.Up;
		return best.y < 0f ? -best : best;
	}

	protected override void OnUpdate()
	{
		if ( !_wheelsReady )
			InitWheels();

		PollDriverInput();
		PoseWheels();
		UpdateEngineAudio();
	}

	void PollDriverInput()
	{
		if ( !Seat.IsValid() )
			return;

		var occupant = Seat.GetOccupant();
		if ( !occupant.IsValid() || occupant.IsProxy )
			return;

		float throttle = (Input.Down( "Forward" ) ? 1f : 0f) - (Input.Down( "Backward" ) ? 1f : 0f);
		float steer = (Input.Down( "Left" ) ? 1f : 0f) - (Input.Down( "Right" ) ? 1f : 0f);
		bool boost = Input.Down( "Run" );
		bool handbrake = Input.Down( "Jump" );

		if ( Networking.IsHost )
		{
			_inputThrottle = throttle;
			_inputSteer = steer;
			_inputBoost = boost;
			_inputHandbrake = handbrake;
			return;
		}

		if ( MathF.Abs( throttle - _sentThrottle ) > 0.01f
			|| MathF.Abs( steer - _sentSteer ) > 0.01f
			|| boost != _sentBoost
			|| handbrake != _sentHandbrake )
		{
			_sentThrottle = throttle;
			_sentSteer = steer;
			_sentBoost = boost;
			_sentHandbrake = handbrake;
			SubmitDriverInput( throttle, steer, boost, handbrake );
		}
	}

	[Rpc.Host]
	void SubmitDriverInput( float throttle, float steer, bool boost, bool handbrake )
	{
		var occupant = Seat.IsValid() ? Seat.GetOccupant() : null;
		if ( !occupant.IsValid() )
			return;

		if ( Rpc.Caller is not null && occupant.Network.Owner != Rpc.Caller )
			return;

		_inputThrottle = Math.Clamp( throttle, -1f, 1f );
		_inputSteer = Math.Clamp( steer, -1f, 1f );
		_inputBoost = boost;
		_inputHandbrake = handbrake;
	}

	protected override void OnFixedUpdate()
	{
		if ( !Networking.IsHost || _def is null || !_body.IsValid() || !_wheelsReady )
			return;

		bool occupied = Seat.IsValid() && Seat.IsOccupied;
		IsEngineOn = occupied;

		if ( !occupied )
		{
			_inputThrottle = 0f;
			_inputSteer = 0f;
			_inputBoost = false;
			_inputHandbrake = true;
		}

		var tx = WorldTransform;
		var up = tx.Rotation.Up;
		var fwd = tx.Rotation.Forward;
		float fwdSpeed = Vector3.Dot( _body.Velocity, fwd );
		ForwardSpeed = fwdSpeed;

		// Speed-sensitive steering so high-speed driving stays controllable.
		float speedFactor = 1f - Math.Clamp( MathF.Abs( fwdSpeed ) / (_def.MaxSpeed * 1.4f), 0f, 0.58f );
		float targetSteer = _inputSteer * _def.MaxSteerAngle * speedFactor;
		SteerAngle = SteerAngle.LerpTo( targetSteer, Math.Clamp( Time.Delta * 10f, 0f, 1f ) );

		bool boosting = occupied && _inputBoost && _inputThrottle > 0.1f && !_inputHandbrake;
		Boosting = boosting;
		Handbraking = _inputHandbrake;
		ThrottleAmount = occupied ? MathF.Abs( _inputThrottle ) : 0f;

		float mass = MathF.Max( 100f, _body.Mass );
		float perWheelMass = mass / _wheels.Count;
		float restPlusRadius = _def.SuspensionRest + _def.WheelRadius;
		int grounded = 0;

		var compVec = Vector4.Zero;

		for ( int i = 0; i < _wheels.Count; i++ )
		{
			var w = _wheels[i];
			var wheelOrigin = tx.PointToWorld( w.RestPos + Vector3.Up * (_def.SuspensionRest * 0.5f) );
			float rayLen = restPlusRadius + _def.SuspensionRest * 0.5f;

			var tr = Scene.Trace.Ray( wheelOrigin, wheelOrigin - up * rayLen )
				.IgnoreGameObjectHierarchy( GameObject )
				.WithoutTags( "player", "trigger" )
				.Run();

			if ( !tr.Hit )
			{
				w.Compression = 0f;
				continue;
			}

			grounded++;
			float distFromRest = tr.Distance - (_def.SuspensionRest * 0.5f);
			float compression = Math.Clamp( restPlusRadius - distFromRest, 0f, _def.SuspensionRest * 1.45f );
			w.Compression = compression;

			if ( i == 0 ) compVec.x = compression;
			else if ( i == 1 ) compVec.y = compression;
			else if ( i == 2 ) compVec.z = compression;
			else if ( i == 3 ) compVec.w = compression;

			var contact = tr.HitPosition;
			var pointVel = _body.GetVelocityAtPoint( contact );

			// 1. Suspension spring + damper force along chassis up.
			float vertVel = Vector3.Dot( pointVel, up );
			float springF = compression * _def.SuspensionStiffness * perWheelMass;
			float damperF = -vertVel * _def.SuspensionDamping * perWheelMass;
			float totalSusp = MathF.Max( 0f, springF + damperF );
			_body.ApplyForceAt( contact, up * totalSusp );

			// Wheel local heading on ground plane.
			var wheelRot = w.Steer ? Rotation.FromAxis( up, SteerAngle ) * tx.Rotation : tx.Rotation;
			var wheelFwd = Vector3.VectorPlaneProject( wheelRot.Forward, tr.Normal ).Normal;
			var wheelRight = Vector3.VectorPlaneProject( wheelRot.Right, tr.Normal ).Normal;

			float longVel = Vector3.Dot( pointVel, wheelFwd );
			float latVel = Vector3.Dot( pointVel, wheelRight );

			// 2. Lateral tire grip (reduced on handbrake for drifting).
			float grip = _inputHandbrake && !w.Steer ? _def.LateralGrip * 0.25f : _def.LateralGrip;
			var lateralForce = -wheelRight * (latVel * grip * perWheelMass);
			_body.ApplyForceAt( contact, lateralForce );

			// 3. Drive / braking / rolling drag.
			if ( _inputHandbrake )
			{
				float brakeDrag = -longVel * 6.5f * perWheelMass;
				_body.ApplyForceAt( contact, wheelFwd * brakeDrag );
			}
			else if ( w.Drive && occupied && MathF.Abs( _inputThrottle ) > 0.05f )
			{
				bool reversing = _inputThrottle < 0f;
				bool braking = (reversing && longVel > 35f) || (!reversing && longVel < -35f);
				if ( braking )
				{
					_body.ApplyForceAt( contact, wheelFwd * (-MathF.Sign( longVel ) * _def.EngineForce * 1.8f * perWheelMass) );
				}
				else
				{
					float maxSpd = reversing ? _def.MaxSpeed * 0.45f : (boosting ? _def.BoostSpeed : _def.MaxSpeed);
					float boostMult = boosting ? 1.65f : 1.0f;
					if ( MathF.Abs( longVel ) < maxSpd )
					{
						float driveMag = _inputThrottle * _def.EngineForce * boostMult * perWheelMass;
						_body.ApplyForceAt( contact, wheelFwd * driveMag );
					}
				}
			}
			else
			{
				// Gentle rolling resistance when coasting.
				float coast = occupied ? 0.55f : 3.2f;
				_body.ApplyForceAt( contact, wheelFwd * (-longVel * coast * perWheelMass) );
			}
		}

		WheelCompressions = compVec;

		// Stabilize 2-wheelers (Chopper / Coil Bike) so they stay upright and lean smoothly into turns.
		if ( _def.IsTwoWheeler )
		{
			float desiredLeanDeg = -SteerAngle * Math.Clamp( MathF.Abs( fwdSpeed ) / 320f, 0f, 0.55f );
			var desiredUp = Rotation.FromAxis( fwd, desiredLeanDeg ) * Vector3.Up;
			var tiltAxis = Vector3.Cross( up, desiredUp );
			_body.ApplyTorque( tiltAxis * (mass * 420f) - _body.AngularVelocity * (mass * 45f) );
		}
		else if ( grounded > 0 )
		{
			// Light yaw/roll damping so heavy cars don't oscillate.
			_body.AngularDamping = 1.8f;
		}
		else
		{
			_body.AngularDamping = 0.6f;
		}
	}

	void PoseWheels()
	{
		if ( !_wheelsReady || !Renderer.IsValid() )
			return;

		var tx = WorldTransform;
		float radius = MathF.Max( 6f, _def?.WheelRadius ?? 18f );

		for ( int i = 0; i < _wheels.Count; i++ )
		{
			var w = _wheels[i];
			float targetComp = i switch
			{
				0 => WheelCompressions.x,
				1 => WheelCompressions.y,
				2 => WheelCompressions.z,
				3 => WheelCompressions.w,
				_ => w.Compression
			};

			w.VisualCompression = w.VisualCompression.LerpTo( targetComp, Math.Clamp( Time.Delta * 22f, 0f, 1f ) );

			if ( !Handbraking )
				w.SpinAngle = (w.SpinAngle + (ForwardSpeed / radius).RadianToDegree() * Time.Delta) % 360f;

			var boneObj = Renderer.GetBoneObject( w.BoneIndex );
			if ( !boneObj.IsValid() )
				continue;

			boneObj.Flags |= GameObjectFlags.ProceduralBone;

			float eqCompression = 850f / MathF.Max( 1f, _def?.SuspensionStiffness ?? 175f );
			float zOffset = Math.Clamp( w.VisualCompression - eqCompression, -5f, 6f );
			var steerRot = w.Steer ? Rotation.FromAxis( Vector3.Up, SteerAngle ) : Rotation.Identity;
			var spinRot = Rotation.FromAxis( w.SpinAxis, w.SpinAngle );

			var localPos = w.RestPos + Vector3.Up * zOffset;
			var localRot = steerRot * spinRot * w.RestRot;
			boneObj.WorldTransform = tx.ToWorld( new global::Transform( localPos, localRot ) );
		}

		if ( _steeringWheelBone >= 0 )
		{
			var swObj = Renderer.GetBoneObject( _steeringWheelBone );
			if ( swObj.IsValid() )
			{
				swObj.Flags |= GameObjectFlags.ProceduralBone;
				var turn = Rotation.FromAxis( Vector3.Backward, -SteerAngle * 3.2f );
				swObj.WorldTransform = tx.ToWorld( new global::Transform( _steeringWheelRestPos, turn * _steeringWheelRestRot ) );
			}
		}
	}

	void UpdateEngineAudio()
	{
		if ( Application.IsHeadless || _def is null )
			return;

		var mount = BrutalLegendMount.Current;
		if ( mount is null )
			return;

		if ( IsEngineOn )
		{
			if ( !_engineSound.IsValid() )
			{
				var key = mount.PickSfxKey( _def.EngineBank, _def.EngineLoopPrefix );
				var file = key is not null ? mount.GetOrLoadSoundByKey( key, loop: true ) : null;
				if ( file is not null )
				{
					_engineSound = Sound.PlayFile( file, 0.55f, 1f );
					if ( _engineSound.IsValid() )
						_engineSound.SpacialBlend = 1f;
				}
			}

			if ( _engineSound.IsValid() )
			{
				float speedFrac = Math.Clamp( MathF.Abs( ForwardSpeed ) / MathF.Max( 1f, _def.MaxSpeed ), 0f, 1.5f );
				_engineSound.Position = WorldPosition + Vector3.Up * 32f;
				_engineSound.Pitch = 0.85f + speedFrac * 0.65f + ThrottleAmount * 0.18f + (Boosting ? 0.2f : 0f);
				_engineSound.Volume = 0.45f + speedFrac * 0.25f + ThrottleAmount * 0.2f;
			}

			if ( Boosting )
			{
				if ( !_boostSound.IsValid() )
				{
					var bkey = mount.PickSfxKey( _def.BoostBank, _def.BoostLoopPrefix );
					var bfile = bkey is not null ? mount.GetOrLoadSoundByKey( bkey, loop: true ) : null;
					if ( bfile is not null )
					{
						_boostSound = Sound.PlayFile( bfile, 0.65f, 1f );
						if ( _boostSound.IsValid() )
							_boostSound.SpacialBlend = 1f;
					}
				}
				if ( _boostSound.IsValid() )
					_boostSound.Position = WorldPosition + Vector3.Up * 32f;
			}
			else if ( _boostSound.IsValid() )
			{
				_boostSound.Stop();
			}
		}
		else
		{
			if ( _engineSound.IsValid() )
				_engineSound.Stop();
			if ( _boostSound.IsValid() )
				_boostSound.Stop();
		}
	}

	void ICollisionListener.OnCollisionStart( Collision collision )
	{
		if ( !Networking.IsHost || !_body.IsValid() )
			return;

		float speed = _body.Velocity.Length;
		if ( speed < 220f )
			return;

		var other = collision.Other.GameObject;
		if ( !other.IsValid() )
			return;

		var occupant = Seat.IsValid() ? Seat.GetOccupant() : null;
		if ( occupant.IsValid() && (other == occupant.GameObject || other.IsDescendant( occupant.GameObject )) )
			return;

		var dmg = other.GetComponentInParent<IDamageable>();
		if ( dmg is null )
			return;

		var dir = _body.Velocity.Normal;
		float amount = Math.Clamp( speed * 0.28f, 35f, 300f );
		var info = new DamageInfo
		{
			Damage = amount,
			Attacker = occupant.IsValid() ? occupant.GameObject : GameObject,
			Weapon = GameObject,
			Origin = WorldPosition,
			Position = collision.Contact.Point,
			Impulse = dir * (amount * 22f) + Vector3.Up * 240f
		};
		info.Tags.Add( "vehicle" );
		dmg.OnDamage( info );
	}
}
