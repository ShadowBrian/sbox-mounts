using System;

namespace BrutalLegend;

/// <summary>
/// Drivable Brütal Legend vehicle controller using <see cref="BaseChair"/> for native s&amp;box seating,
/// raycast spring-damper wheel suspension, lateral grip / handbrake drifting, turbo boost,
/// procedural wheel &amp; steering-wheel bone posing, looping FSB4 engine audio, and roadkill impacts.
/// </summary>
[Library( "brutal_vehicle" )]
public sealed partial class BrutalVehicle : Component, Component.IPressable, Component.ICollisionListener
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
		public float Radius;
		public bool Steer;
		public bool Drive;
		public bool AttachToHandlebars;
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
	int _handlebarBone = -1;
	Vector3 _handlebarRestPos;
	Rotation _handlebarRestRot;
	Vector3 _handlebarAxis = Vector3.Up;
	int _frShockPivotBone = -1;
	Vector3 _frShockPivotRestPos;
	Rotation _frShockPivotRestRot;
	int _grinderBone = -1;
	Vector3 _grinderRestPos;
	Rotation _grinderRestRot;
	Vector3 _grinderSpinAxis;
	float _grinderAngle;
	float _scale = 1f;
	bool _hasBreatheAnim;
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
	SoundHandle _squealSound;
	SoundHandle _grinderSound;
	bool _wasEngineOn;
	float _lastImpactTime;
	float _lastGrinderHitTime;

	protected override void OnStart()
	{
		base.OnStart();
		_def = BrutalVehicleCatalog.Find( VehicleId );
		_scale = _def is not null ? MathF.Max( 0.25f, _def.Scale ) : 1f;
		_body = GetComponent<Rigidbody>();
		if ( !Renderer.IsValid() )
			Renderer = GetComponentInChildren<SkinnedModelRenderer>();

		if ( Renderer.IsValid() && Renderer.GameObject != GameObject )
			Renderer.GameObject.LocalScale = Vector3.One * _scale;

		InitWheels();
		SyncSeatPosition();
		EnsureAccessories();

		if ( Networking.IsHost && _body.IsValid() && _def is not null )
		{
			_body.MassOverride = _def.Mass;
			_body.OverrideMassCenter = true;
			_body.MassCenterOverride = new Vector3( 0f, 0f, -10f );
			_body.ResetInertiaTensor();
		}
	}

	void SyncSeatPosition()
	{
		if ( _def is null || !Seat.IsValid() || !Renderer.IsValid() || Renderer.Model is null )
			return;

		var rawBounds = Renderer.Model.Bounds;
		var scaledBounds = new BBox( rawBounds.Mins * _scale, rawBounds.Maxs * _scale );

		var seatBone = Renderer.Model.Bones.GetBone( _def.SeatBone ) ?? Renderer.Model.Bones.GetBone( "Seat" );
		const float CitizenSitPelvisOffset = 29f;
		if ( seatBone is not null )
			Seat.GameObject.LocalPosition = (seatBone.LocalTransform.Position + _def.SeatOffset) * _scale + Vector3.Down * CitizenSitPelvisOffset;

		if ( Seat.EyePosition.IsValid() )
			Seat.EyePosition.LocalPosition = new Vector3( 4f, 0f, 52f );

		if ( GetComponent<BoxCollider>() is { } box )
		{
			float groundZ = MathF.Max( 0f, scaledBounds.Mins.z );
			float wheelClearance = MathF.Min( _def.WheelRadius * _scale * 0.85f, scaledBounds.Size.z * 0.35f );
			var colBox = new BBox(
				new Vector3( scaledBounds.Mins.x * 0.90f, scaledBounds.Mins.y * 0.85f, groundZ + wheelClearance ),
				new Vector3( scaledBounds.Maxs.x * 0.90f, scaledBounds.Maxs.y * 0.85f, scaledBounds.Maxs.z * 0.92f )
			);
			box.Center = colBox.Center;
			box.Scale = Vector3.Max( colBox.Size, new Vector3( 36f, 24f, 24f ) );
		}

		if ( Seat.ExitPoints is null || Seat.ExitPoints.Length == 0 )
			Seat.ExitPoints = BrutalVehiclePrefab.CreateExitPoints( GameObject, scaledBounds );
	}

	async void EnsureAccessories()
	{
		if ( _def?.Accessories is not { Length: > 0 } || !Renderer.IsValid() )
			return;

		var mount = BrutalLegendMount.Current;
		if ( mount is null )
			return;

		var accParent = Renderer.GameObject;
		for ( int i = 0; i < _def.Accessories.Length; i++ )
		{
			var name = $"Accessory_{i}";
			if ( accParent.Children.Any( c => c.Name == name ) )
				continue;

			var model = await Model.LoadAsync( $"mount://{mount.Ident}/{_def.Accessories[i]}.vmdl" );
			if ( model is null || model.IsError || !IsValid || !Renderer.IsValid() )
				continue;

			var accGo = new GameObject( accParent, true, name );
			if ( model.BoneCount > 0 )
			{
				var accSkinned = accGo.AddComponent<SkinnedModelRenderer>();
				accSkinned.Model = model;
				accSkinned.UseAnimGraph = false;
				accSkinned.BoneMergeTarget = Renderer;
			}
			else
			{
				var accStatic = accGo.AddComponent<ModelRenderer>();
				accStatic.Model = model;
			}
		}
	}

	protected override void OnDisabled()
	{
		ReleaseDriverIk();
		base.OnDisabled();
	}

	protected override void OnDestroy()
	{
		ReleaseDriverIk();
		_engineSound?.Stop();
		_boostSound?.Stop();
		_squealSound?.Stop();
		_grinderSound?.Stop();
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
			// Derive each wheel's actual radius from its scaled axle height above the z=0 ground plane
			// so vehicles with smaller front wheels, huge rear wheels, or giant stage wheels sit flush.
			float wheelRadius = MathF.Max( 6f, rest.Position.z * _scale );

			_wheels.Add( new WheelState
			{
				BoneIndex = bone.Index,
				BoneName = boneName,
				RestPos = rest.Position * _scale,
				RestRot = rot,
				SpinAxis = axle,
				Radius = wheelRadius,
				Steer = i < _def.SteerWheels.Length && _def.SteerWheels[i],
				Drive = i < _def.DriveWheels.Length && _def.DriveWheels[i]
			} );
		}

		if ( !string.IsNullOrEmpty( _def.SteeringWheelBone ) && model.Bones.GetBone( _def.SteeringWheelBone ) is { } sw )
		{
			_steeringWheelBone = sw.Index;
			_steeringWheelRestPos = sw.LocalTransform.Position * _scale;
			_steeringWheelRestRot = sw.LocalTransform.Rotation;
		}

		if ( !string.IsNullOrEmpty( _def.HandlebarBone ) && model.Bones.GetBone( _def.HandlebarBone ) is { } hb )
		{
			_handlebarBone = hb.Index;
			_handlebarRestPos = hb.LocalTransform.Position * _scale;
			_handlebarRestRot = hb.LocalTransform.Rotation;
			_handlebarAxis = Vector3.Up;

			// Attach the front steering wheel (and lower fork slider, if present) to the raked handlebar axis
			// so handlebars, upper fork, lower fork, and front wheel turn together as one rigid assembly.
			var frontWheel = _wheels.FirstOrDefault( w => w.Steer );
			if ( frontWheel is not null )
			{
				var toHead = _handlebarRestPos - frontWheel.RestPos;
				if ( toHead.LengthSquared > 1f )
					_handlebarAxis = toHead.Normal;
				frontWheel.AttachToHandlebars = true;
			}

			if ( model.Bones.GetBone( "Fr_ShockPivot" ) is { } fsp )
			{
				_frShockPivotBone = fsp.Index;
				_frShockPivotRestPos = fsp.LocalTransform.Position * _scale;
				_frShockPivotRestRot = fsp.LocalTransform.Rotation;
			}
		}

		if ( !string.IsNullOrEmpty( _def.GrinderBone ) && model.Bones.GetBone( _def.GrinderBone ) is { } gr )
		{
			_grinderBone = gr.Index;
			_grinderRestPos = gr.LocalTransform.Position * _scale;
			_grinderRestRot = gr.LocalTransform.Rotation;
			_grinderSpinAxis = FindLeftAxis( gr.LocalTransform.Rotation );
		}

		_hasBreatheAnim = false;
		for ( int ai = 0; ai < model.AnimationCount; ai++ )
		{
			if ( string.Equals( model.GetAnimationName( ai ), "drive_breathe", StringComparison.OrdinalIgnoreCase ) )
			{
				_hasBreatheAnim = true;
				break;
			}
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
		UpdateDriverSway();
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
		float eqCompression = 850f / MathF.Max( 1f, _def.SuspensionStiffness );
		float maxTravel = MathF.Max( _def.SuspensionRest, eqCompression + 4f );
		int grounded = 0;

		var compVec = Vector4.Zero;

		for ( int i = 0; i < _wheels.Count; i++ )
		{
			var w = _wheels[i];
			float restPlusRadius = eqCompression + w.Radius;
			float castLift = maxTravel * 0.65f;
			var wheelOrigin = tx.PointToWorld( w.RestPos + Vector3.Up * castLift );
			float rayLen = restPlusRadius + castLift;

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
			float distFromRest = tr.Distance - castLift;
			float compression = Math.Clamp( restPlusRadius - distFromRest, 0f, maxTravel );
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

		if ( _grinderBone >= 0 && occupied )
			UpdateGrinderDamage( tx );
	}

	void UpdateGrinderDamage( global::Transform tx )
	{
		if ( Time.Now - _lastGrinderHitTime < 0.18f )
			return;

		// Sweep a capsule across the spinning front spiky roller and shred any IDamageable in its path.
		var center = tx.PointToWorld( _grinderRestPos );
		float halfWidth = 135f * _scale;
		float rollerRadius = 42f * _scale;
		var leftPt = center + tx.Rotation.Left * halfWidth;
		var rightPt = center + tx.Rotation.Right * halfWidth;

		var occupant = Seat.IsValid() ? Seat.GetOccupant() : null;
		var hitSet = new HashSet<GameObject>();

		foreach ( var tr in Scene.Trace.Sphere( rollerRadius, leftPt, rightPt )
			.IgnoreGameObjectHierarchy( GameObject )
			.WithoutTags( "trigger" )
			.RunAll() )
		{
			if ( !tr.Hit || !tr.GameObject.IsValid() )
				continue;

			var other = tr.GameObject;
			if ( occupant.IsValid() && (other == occupant.GameObject || other.IsDescendant( occupant.GameObject )) )
				continue;

			var dmg = other.GetComponentInParent<IDamageable>();
			if ( dmg is null )
				continue;

			var rootObj = (dmg as Component)?.GameObject ?? other;
			if ( !hitSet.Add( rootObj ) )
				continue;

			var info = new DamageInfo
			{
				Damage = 65f + MathF.Abs( ForwardSpeed ) * 0.15f,
				Attacker = occupant.IsValid() ? occupant.GameObject : GameObject,
				Weapon = GameObject,
				Origin = center,
				Position = tr.HitPosition,
				Impulse = tx.Rotation.Forward * 900f + Vector3.Up * 380f
			};
			info.Tags.Add( "vehicle" );
			info.Tags.Add( "crusher" );
			dmg.OnDamage( info );
		}

		if ( hitSet.Count > 0 )
		{
			_lastGrinderHitTime = Time.Now;
			BroadcastImpactSfx( true, 0.85f );
		}
	}

	void PoseWheels()
	{
		if ( !_wheelsReady || !Renderer.IsValid() )
			return;

		if ( _hasBreatheAnim )
		{
			if ( IsEngineOn )
			{
				if ( Renderer.Sequence.Name != "drive_breathe" )
				{
					Renderer.Sequence.Name = "drive_breathe";
					Renderer.Sequence.Looping = true;
				}
				Renderer.PlaybackRate = 0.8f + ThrottleAmount * 0.6f + (Boosting ? 0.5f : 0f);
			}
			else if ( !string.IsNullOrEmpty( Renderer.Sequence.Name ) )
			{
				Renderer.Sequence.Name = null;
			}
		}

		var tx = WorldTransform;
		var boneScale = Vector3.One * _scale;

		float eqCompression = 850f / MathF.Max( 1f, _def?.SuspensionStiffness ?? 175f );
		var forkTurn = _handlebarBone >= 0 ? Rotation.FromAxis( _handlebarAxis, SteerAngle ) : Rotation.Identity;
		float frontZOffset = 0f;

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
				w.SpinAngle = (w.SpinAngle + (ForwardSpeed / MathF.Max( 6f, w.Radius )).RadianToDegree() * Time.Delta) % 360f;

			var boneObj = Renderer.GetBoneObject( w.BoneIndex );
			if ( !boneObj.IsValid() )
				continue;

			boneObj.Flags |= GameObjectFlags.ProceduralBone;

			float zOffset = Math.Clamp( w.VisualCompression - eqCompression, -5f, 6f );
			var spinRot = Rotation.FromAxis( w.SpinAxis, w.SpinAngle );

			Vector3 localPos;
			Rotation localRot;
			if ( w.AttachToHandlebars && _handlebarBone >= 0 )
			{
				frontZOffset = zOffset;
				localPos = _handlebarRestPos + forkTurn * (w.RestPos - _handlebarRestPos) + _handlebarAxis * zOffset;
				localRot = forkTurn * spinRot * w.RestRot;
			}
			else
			{
				var steerRot = w.Steer ? Rotation.FromAxis( Vector3.Up, SteerAngle ) : Rotation.Identity;
				localPos = w.RestPos + Vector3.Up * zOffset;
				localRot = steerRot * spinRot * w.RestRot;
			}

			boneObj.WorldTransform = new global::Transform( tx.PointToWorld( localPos ), tx.Rotation * localRot, boneScale );
		}

		if ( _steeringWheelBone >= 0 )
		{
			var swObj = Renderer.GetBoneObject( _steeringWheelBone );
			if ( swObj.IsValid() )
			{
				swObj.Flags |= GameObjectFlags.ProceduralBone;
				var turn = Rotation.FromAxis( Vector3.Backward, -SteerAngle * 3.2f );
				swObj.WorldTransform = new global::Transform( tx.PointToWorld( _steeringWheelRestPos ), tx.Rotation * (turn * _steeringWheelRestRot), boneScale );
			}
		}

		if ( _handlebarBone >= 0 )
		{
			var hbObj = Renderer.GetBoneObject( _handlebarBone );
			if ( hbObj.IsValid() )
			{
				hbObj.Flags |= GameObjectFlags.ProceduralBone;
				hbObj.WorldTransform = new global::Transform( tx.PointToWorld( _handlebarRestPos ), tx.Rotation * (forkTurn * _handlebarRestRot), boneScale );
			}

			if ( _frShockPivotBone >= 0 )
			{
				var fspObj = Renderer.GetBoneObject( _frShockPivotBone );
				if ( fspObj.IsValid() )
				{
					fspObj.Flags |= GameObjectFlags.ProceduralBone;
					var fspPos = _handlebarRestPos + forkTurn * (_frShockPivotRestPos - _handlebarRestPos) + _handlebarAxis * frontZOffset;
					fspObj.WorldTransform = new global::Transform( tx.PointToWorld( fspPos ), tx.Rotation * (forkTurn * _frShockPivotRestRot), boneScale );
				}
			}
		}

		if ( _grinderBone >= 0 )
		{
			if ( IsEngineOn )
				_grinderAngle = (_grinderAngle + (280f + ThrottleAmount * 220f + (Boosting ? 240f : 0f)) * Time.Delta) % 360f;

			var grObj = Renderer.GetBoneObject( _grinderBone );
			if ( grObj.IsValid() )
			{
				grObj.Flags |= GameObjectFlags.ProceduralBone;
				var spin = Rotation.FromAxis( _grinderSpinAxis, _grinderAngle );
				grObj.WorldTransform = new global::Transform( tx.PointToWorld( _grinderRestPos ), tx.Rotation * (spin * _grinderRestRot), boneScale );
			}
		}
	}

	void PlayOneShotSfx( string bank, string prefix, float volume = 0.7f, float pitch = 1f )
	{
		if ( Application.IsHeadless || string.IsNullOrEmpty( bank ) || string.IsNullOrEmpty( prefix ) )
			return;

		var mount = BrutalLegendMount.Current;
		if ( mount is null )
			return;

		var key = mount.PickSfxKey( bank, prefix );
		var file = key is not null ? mount.GetOrLoadSoundByKey( key, loop: false ) : null;
		if ( file is null )
			return;

		var handle = Sound.PlayFile( file, volume, pitch );
		if ( handle.IsValid() )
		{
			handle.Position = WorldPosition + Vector3.Up * 32f;
			handle.SpacialBlend = 1f;
		}
	}

	void UpdateEngineAudio()
	{
		if ( Application.IsHeadless || _def is null )
			return;

		var mount = BrutalLegendMount.Current;
		if ( mount is null )
			return;

		if ( IsEngineOn != _wasEngineOn )
		{
			_wasEngineOn = IsEngineOn;
			if ( IsEngineOn )
				PlayOneShotSfx( _def.StartBank, _def.StartPrefix, 0.75f );
			else
				PlayOneShotSfx( _def.StopBank, _def.StopPrefix, 0.7f );
		}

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

			bool squealing = Handbraking && MathF.Abs( ForwardSpeed ) > 160f;
			if ( squealing )
			{
				if ( !_squealSound.IsValid() )
				{
					var skey = mount.PickSfxKey( "Vehicles_Common_RSX", "Vehicle_TireSqueal" );
					var sfile = skey is not null ? mount.GetOrLoadSoundByKey( skey, loop: true ) : null;
					if ( sfile is not null )
					{
						_squealSound = Sound.PlayFile( sfile, 0.55f, 1f );
						if ( _squealSound.IsValid() )
							_squealSound.SpacialBlend = 1f;
					}
				}
				if ( _squealSound.IsValid() )
					_squealSound.Position = WorldPosition + Vector3.Up * 16f;
			}
			else if ( _squealSound.IsValid() )
			{
				_squealSound.Stop();
			}

			if ( _grinderBone >= 0 )
			{
				if ( !_grinderSound.IsValid() )
				{
					var gkey = mount.PickSfxKey( "A11_Stage", "A11_Stage_rollerspikes" );
					var gfile = gkey is not null ? mount.GetOrLoadSoundByKey( gkey, loop: true ) : null;
					if ( gfile is not null )
					{
						_grinderSound = Sound.PlayFile( gfile, 0.55f, 1f );
						if ( _grinderSound.IsValid() )
							_grinderSound.SpacialBlend = 1f;
					}
				}
				if ( _grinderSound.IsValid() )
				{
					_grinderSound.Position = WorldTransform.PointToWorld( _grinderRestPos );
					_grinderSound.Pitch = 0.9f + ThrottleAmount * 0.25f + (Boosting ? 0.2f : 0f);
				}
			}
		}
		else
		{
			if ( _engineSound.IsValid() )
				_engineSound.Stop();
			if ( _boostSound.IsValid() )
				_boostSound.Stop();
			if ( _squealSound.IsValid() )
				_squealSound.Stop();
			if ( _grinderSound.IsValid() )
				_grinderSound.Stop();
		}
	}

	[Rpc.Broadcast]
	void BroadcastImpactSfx( bool isFlesh, float volume )
	{
		PlayOneShotSfx( "Vehicles_Common_RSX", isFlesh ? "Vehicle_Impact_Flesh" : "Vehicle_Impact_Metal", volume, Game.Random.Float( 0.92f, 1.08f ) );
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
		{
			if ( speed > 280f && Time.Now - _lastImpactTime > 0.35f )
			{
				_lastImpactTime = Time.Now;
				BroadcastImpactSfx( false, Math.Clamp( speed / 700f, 0.35f, 0.85f ) );
			}
			return;
		}

		if ( Time.Now - _lastImpactTime > 0.2f )
		{
			_lastImpactTime = Time.Now;
			BroadcastImpactSfx( true, Math.Clamp( speed / 600f, 0.45f, 0.9f ) );
		}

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
