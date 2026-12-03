using System;
using Sandbox.Npcs;
using Sandbox.Npcs.Layers;
using Sandbox.Npcs.Schedules;

namespace BrutalLegend;

[Library( "brutal_npc" )]
public sealed class BrutalNpc : BaseNpc, Component.IPressable
{
	[Property] public string NpcId { get; set; }
	[Property] public float WalkSpeed { get; set; } = 110f;
	[Property] public float RunSpeed { get; set; } = 230f;
	[Property] public float AttackDamage { get; set; } = 18f;
	[Property] public float AttackRange { get; set; } = 78f;
	[Property] public float AttackCooldown { get; set; } = 1.15f;
	[Property] public float HitDelayFraction { get; set; } = 0.42f;

	[Sync( SyncFlags.FromHost )] public GameObject Leader { get; set; }
	[Sync( SyncFlags.FromHost )] string ActionSequence { get; set; }
	[Sync( SyncFlags.FromHost )] int ActionSerial { get; set; }
	[Sync( SyncFlags.FromHost )] bool Dying { get; set; }

	BrutalNpcDefinition _def;
	string _idleAnim;
	string _walkAnim;
	string _runAnim;
	string _deathAnim;
	readonly List<string> _attackAnims = [];
	readonly List<string> _flinchAnims = [];
	bool _animsResolved;

	int _observedActionSerial;
	bool _playingAction;
	TimeUntil _clientActionEnd;

	GameObject _target;
	[Sync( SyncFlags.FromHost )] TimeUntil TargetMemory { get; set; }
	TimeUntil _nextRepath;
	TimeUntil _nextAttack;
	[Sync( SyncFlags.FromHost )] TimeUntil ActionLock { get; set; }
	[Sync( SyncFlags.FromHost )] TimeUntil FlinchCooldown { get; set; }
	[Sync( SyncFlags.FromHost )] TimeUntil FinishDeathTime { get; set; }
	[Sync( SyncFlags.FromHost )] TimeUntil NextVoiceTime { get; set; }
	[Sync( SyncFlags.FromHost )] TimeUntil NextChatterTime { get; set; }
	bool _strikePending;
	TimeUntil _strikeTime;
	GameObject _strikeTarget;
	SoundHandle _voiceHandle;

	static readonly string[] VoicePrefixesTalk = ["ESCO", "IDLE", "IDNB", "ROAD", "OWAI", "OWVG", "CASC", "AAMS", "EDBM", "CPOI"];
	static readonly string[] VoicePrefixesAttack = ["ATME", "ATKE", "ATMA", "ATMB", "ATMD", "ATIA", "ATIB", "ATUA", "ATUB", "ATUD", "BDBC", "DOVI", "LION", "ROAD"];
	static readonly string[] VoicePrefixesHurt = ["DMLH", "DMEL", "BLED", "BLOK"];
	static readonly string[] VoicePrefixesDeath = ["BDDF", "BLED", "DMLH"];
	static readonly string[] VoicePrefixesIdle = ["IDLE", "IDNB", "OWAI"];

	bool HasArticulatedRagdoll => Renderer.IsValid() && Renderer.Model?.Physics?.Parts?.Count > 1;
	bool CanFollow( GameObject source ) =>
		Faction == BrutalFactions.Ironheade
		&& !Dying
		&& (!source.IsValid() || GetDisposition( source ) != Disposition.Hostile);

	protected override void OnStart()
	{
		base.OnStart();

		if ( Networking.IsHost && Components.Get<NavigationLayer>() is { } nav )
			nav.MovementMode = NavigationLayer.MovementModes.Kinematic;

		_def = BrutalNpcCatalog.Find( NpcId );
		ResolveAnimations();
		_observedActionSerial = ActionSerial;
		if ( Networking.IsHost )
			NextChatterTime = Game.Random.Float( 8f, 22f );
	}

	protected override void OnDestroy()
	{
		_voiceHandle?.Stop();
		base.OnDestroy();
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e )
	{
		if ( !CanFollow( e.Source.GameObject ) )
			return null;

		return Leader.IsValid()
			? new IPressable.Tooltip( "#npc.action.stop_following", "person_off", null )
			: new IPressable.Tooltip( "#npc.action.follow", "follow_the_signs", null );
	}

	bool IPressable.CanPress( IPressable.Event e ) => CanFollow( e.Source.GameObject );

	bool IPressable.Press( IPressable.Event e )
	{
		ToggleFollow( e.Source.GameObject );
		return true;
	}

	[Rpc.Host]
	void ToggleFollow( GameObject source )
	{
		if ( !CanFollow( source ) )
			return;

		var player = source?.GetComponentInParent<PlayerController>();
		if ( !player.IsValid() || player.WorldPosition.DistanceSquared( WorldPosition ) > 180f * 180f )
			return;

		if ( Rpc.Caller is not null && player.Network.Owner != Rpc.Caller )
			return;

		Leader = Leader == player.GameObject ? null : player.GameObject;
		EndCurrentSchedule();
		Movement?.Stop();

		// Always play a voice line when the player interacts with E (especially Jack Black / Eddie!).
		TrySpeak( VoicePrefixesTalk, force: true );
	}

	protected override void SetupRelationships()
	{
		base.SetupRelationships();

		switch ( Faction )
		{
			case BrutalFactions.Ironheade:
				SetRelationship( Factions.Player, Disposition.Friendly );
				SetRelationship( Factions.Ally, Disposition.Friendly );
				SetRelationship( Factions.Citizen, Disposition.Friendly );
				SetRelationship( BrutalFactions.Ironheade, Disposition.Friendly );
				SetRelationship( BrutalFactions.DrowningDoom, Disposition.Hostile );
				SetRelationship( BrutalFactions.TaintedCoil, Disposition.Hostile );
				SetRelationship( BrutalFactions.Wildlife, Disposition.Hostile );
				SetRelationship( Factions.Enemy, Disposition.Hostile );
				SetRelationship( Factions.Monster, Disposition.Hostile );
				break;

			case BrutalFactions.DrowningDoom:
				SetRelationship( BrutalFactions.DrowningDoom, Disposition.Friendly );
				SetRelationship( Factions.Player, Disposition.Hostile );
				SetRelationship( Factions.Ally, Disposition.Hostile );
				SetRelationship( Factions.Citizen, Disposition.Hostile );
				SetRelationship( BrutalFactions.Ironheade, Disposition.Hostile );
				SetRelationship( BrutalFactions.TaintedCoil, Disposition.Hostile );
				SetRelationship( BrutalFactions.Wildlife, Disposition.Hostile );
				SetRelationship( Factions.Monster, Disposition.Hostile );
				break;

			case BrutalFactions.TaintedCoil:
				SetRelationship( BrutalFactions.TaintedCoil, Disposition.Friendly );
				SetRelationship( Factions.Player, Disposition.Hostile );
				SetRelationship( Factions.Ally, Disposition.Hostile );
				SetRelationship( Factions.Citizen, Disposition.Hostile );
				SetRelationship( BrutalFactions.Ironheade, Disposition.Hostile );
				SetRelationship( BrutalFactions.DrowningDoom, Disposition.Hostile );
				SetRelationship( BrutalFactions.Wildlife, Disposition.Hostile );
				SetRelationship( Factions.Monster, Disposition.Hostile );
				break;

			case BrutalFactions.Wildlife:
				SetRelationship( BrutalFactions.Wildlife, Disposition.Friendly );
				SetRelationship( Factions.Player, Disposition.Hostile );
				SetRelationship( Factions.Ally, Disposition.Hostile );
				SetRelationship( Factions.Citizen, Disposition.Hostile );
				SetRelationship( BrutalFactions.Ironheade, Disposition.Hostile );
				SetRelationship( BrutalFactions.DrowningDoom, Disposition.Hostile );
				SetRelationship( BrutalFactions.TaintedCoil, Disposition.Hostile );
				SetRelationship( Factions.Enemy, Disposition.Hostile );
				break;
		}
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();

		if ( !_animsResolved )
			ResolveAnimations();

		if ( _voiceHandle.IsValid() )
			_voiceHandle.Position = WorldPosition + Vector3.Up * EyeHeight;

		if ( Networking.IsHost )
		{
			if ( Dying )
			{
				if ( FinishDeathTime )
					FinishDeath();

				UpdateAnimation();
				return;
			}

			UpdateCombat();
		}

		UpdateAnimation();
	}

	protected override BaseSchedule SelectSchedule()
	{
		if ( Dying || IsTargetValid( _target ) || Leader.IsValid() )
			return null;

		return GetSchedule<WanderSchedule>();
	}

	protected override void OnDamaged( IDamageable.DamageEvent e )
	{
		base.OnDamaged( e );

		if ( Dying || !Networking.IsHost )
			return;

		var instigator = e.Instigator;
		if ( instigator.IsValid() && instigator != GameObject )
		{
			// Retaliate against anyone who attacks us (unless they're in our own faction).
			var otherNpc = instigator.GetComponentInParent<BaseNpc>();
			if ( otherNpc is null || otherNpc.Faction != Faction )
			{
				if ( Leader == instigator )
					Leader = null;

				SetRelationship( instigator, Disposition.Hostile, priority: 10 );
				_target = instigator;
				TargetMemory = 10f;
				EndCurrentSchedule();
			}
		}

		PlayHurtSound();

		if ( e.AcceptedDamage >= 12f && FlinchCooldown && ActionLock && _flinchAnims.Count > 0 )
		{
			var flinch = _flinchAnims[Game.Random.Int( 0, _flinchAnims.Count - 1 )];
			TriggerAction( flinch, 0.45f );
			FlinchCooldown = 1.8f;
			_strikePending = false;
		}
	}

	protected override bool BeginDeathSequence( IDamageable.DeathEvent death )
	{
		_strikePending = false;
		_target = null;
		Leader = null;
		Movement?.Stop();
		PlayDeathSound();

		// Biped characters have full 16-part articulated ragdolls in BrutalModel.Physics.cs.
		if ( HasArticulatedRagdoll )
			return false;

		// Quadrupeds / spiders without articulated ragdolls play their authored death animation.
		if ( !string.IsNullOrEmpty( _deathAnim ) )
		{
			Dying = true;
			float dur = EstimateClipDuration( _deathAnim, 1.4f );
			FinishDeathTime = Math.Clamp( dur, 0.8f, 3.0f );
			return true;
		}

		return false;
	}

	protected override GameObject CreateRagdoll()
	{
		if ( !HasArticulatedRagdoll )
			return null;

		var ragdoll = base.CreateRagdoll();
		if ( ragdoll.IsValid() && ragdoll.GetComponentInChildren<SkinnedModelRenderer>() is { } ragdollRenderer )
		{
			foreach ( var merged in GetComponentsInChildren<SkinnedModelRenderer>() )
			{
				if ( merged == Renderer || merged.BoneMergeTarget != Renderer )
					continue;

				merged.GameObject.SetParent( ragdollRenderer.GameObject, keepWorldPosition: false );
				merged.LocalTransform = global::Transform.Zero;
				merged.BoneMergeTarget = ragdollRenderer;
			}

			foreach ( var att in GetComponentsInChildren<BrutalBoneAttachment>() )
			{
				att.GameObject.SetParent( ragdoll, keepWorldPosition: true );
				att.Target = ragdollRenderer;
			}

			if ( GetComponent<BrutalHairPhysics>() is { } hair && BrutalHairPhysics.HasHairChains( ragdollRenderer.Model ) )
			{
				ragdollRenderer.CreateBoneObjects = true;
				var ragdollHair = ragdoll.AddComponent<BrutalHairPhysics>();
				ragdollHair.Renderer = ragdollRenderer;
				ragdollHair.Gravity = hair.Gravity;
				ragdollHair.Damping = hair.Damping;
				ragdollHair.RootStiffness = hair.RootStiffness;
				ragdollHair.TipStiffness = hair.TipStiffness;
			}
		}

		return ragdoll;
	}

	void UpdateCombat()
	{
		if ( _strikePending && _strikeTime )
		{
			_strikePending = false;
			PerformMeleeStrike();
		}

		var visible = Senses?.FindNearestVisible( Disposition.Hostile );
		if ( IsTargetValid( visible ) )
		{
			bool acquired = !_target.IsValid();
			_target = visible;
			TargetMemory = 6f;
			if ( acquired )
				EndCurrentSchedule();
		}
		else if ( !IsTargetValid( _target ) || TargetMemory )
		{
			_target = null;
		}

		if ( !_target.IsValid() )
		{
			UpdateFollow();
			if ( NextChatterTime )
			{
				NextChatterTime = Game.Random.Float( 14f, 28f );
				if ( Game.Random.Float() < 0.45f )
					TrySpeak( VoicePrefixesIdle );
			}
			return;
		}

		Animation?.SetLookTarget( _target );

		var toTarget = _target.WorldPosition - WorldPosition;
		var flatDir = toTarget.WithZ( 0 );
		float dist = flatDir.Length;
		float vertDist = MathF.Abs( toTarget.z );

		if ( !ActionLock )
		{
			Movement?.Stop();
			FaceDirection( flatDir );
			return;
		}

		if ( dist <= AttackRange && vertDist <= 88f )
		{
			Movement?.Stop();
			FaceDirection( flatDir );

			if ( _nextAttack )
				StartMeleeAttack( _target );

			return;
		}

		if ( _nextRepath )
		{
			_nextRepath = 0.2f;
			Movement?.MoveTo( _target.WorldPosition, MathF.Max( 24f, AttackRange * 0.65f ), RunSpeed, _target );
		}
	}

	void StartMeleeAttack( GameObject target )
	{
		string clip = _attackAnims.Count > 0
			? _attackAnims[Game.Random.Int( 0, _attackAnims.Count - 1 )]
			: null;

		float dur = clip is not null ? EstimateClipDuration( clip, 0.85f ) : 0.65f;
		dur = Math.Clamp( dur, 0.45f, 1.8f );

		if ( clip is not null )
			TriggerAction( clip, dur );
		else
			ActionLock = 0.45f;

		_nextAttack = MathF.Max( AttackCooldown, dur * 0.9f );
		_strikeTarget = target;
		_strikeTime = dur * Math.Clamp( HitDelayFraction, 0.2f, 0.75f );
		_strikePending = true;

		PlaySwingSound();
		if ( Game.Random.Float() < 0.35f )
			TrySpeak( VoicePrefixesAttack );
	}

	void PerformMeleeStrike()
	{
		var target = _strikeTarget;
		_strikeTarget = null;

		if ( !IsTargetValid( target ) )
			return;

		var delta = target.WorldPosition - WorldPosition;
		float dist = delta.WithZ( 0 ).Length;
		if ( dist > AttackRange * 1.35f || MathF.Abs( delta.z ) > 96f )
			return;

		var dir = delta.Normal;
		var origin = WorldPosition + Vector3.Up * (EyeHeight * 0.75f);
		var hitPos = target.WorldPosition + Vector3.Up * 36f;

		var damage = new DamageInfo
		{
			Damage = AttackDamage,
			Attacker = GameObject,
			Weapon = GameObject,
			Origin = origin,
			Position = hitPos,
			Impulse = dir * (AttackDamage * 14f) + Vector3.Up * 90f
		};
		damage.Tags.Add( "melee" );

		PlayImpactSound( hitPos );
		target.GetComponentInParent<IDamageable>()?.OnDamage( damage );
	}

	void UpdateFollow()
	{
		if ( !Leader.IsValid() )
			return;

		if ( Leader.GetComponentInParent<IDamageable>() is { MaxHealth: > 0, Health: <= 0 }
			|| GetDisposition( Leader ) == Disposition.Hostile )
		{
			Leader = null;
			Movement?.Stop();
			return;
		}

		var delta = Leader.WorldPosition - WorldPosition;
		float dist = delta.WithZ( 0 ).Length;

		if ( dist <= 135f )
		{
			Movement?.Stop();
			Animation?.SetLookTarget( Leader );
			return;
		}

		if ( _nextRepath )
		{
			_nextRepath = 0.25f;
			float speed = dist > 260f ? RunSpeed : WalkSpeed;
			Movement?.MoveTo( Leader.WorldPosition, 105f, speed, Leader );
		}
	}

	void PlaySwingSound()
	{
		var mount = BrutalLegendMount.Current;
		var sounds = _def?.Sounds;
		if ( mount is null || sounds is null || string.IsNullOrEmpty( sounds.SwingBank ) )
			return;

		var key = mount.PickSfxKey( sounds.SwingBank, sounds.SwingPrefixes );
		if ( key is not null )
			PlaySoundKey( key, WorldPosition + Vector3.Up * (EyeHeight * 0.7f), 0.85f, Game.Random.Float( 0.94f, 1.08f ), false );
	}

	void PlayImpactSound( Vector3 pos )
	{
		var mount = BrutalLegendMount.Current;
		if ( mount is null )
			return;

		var sounds = _def?.Sounds;
		string key = !string.IsNullOrEmpty( sounds?.ImpactBank )
			? mount.PickSfxKey( sounds.ImpactBank, sounds.ImpactPrefixes )
			: null;

		key ??= mount.PickSfxKey( "Faction_Common", "Blade_Impact_Flesh_" );
		if ( key is not null )
			PlaySoundKey( key, pos, 0.9f, Game.Random.Float( 0.92f, 1.08f ), false );
	}

	void PlayHurtSound()
	{
		var mount = BrutalLegendMount.Current;
		var sounds = _def?.Sounds;
		if ( mount is null || sounds is null )
			return;

		if ( !string.IsNullOrEmpty( sounds.HurtBank ) && NextVoiceTime )
		{
			var sfxKey = mount.PickSfxKey( sounds.HurtBank, sounds.HurtPrefixes );
			if ( sfxKey is not null )
			{
				NextVoiceTime = 1.4f;
				PlaySoundKey( sfxKey, WorldPosition + Vector3.Up * EyeHeight, 0.9f, Game.Random.Float( 0.95f, 1.06f ), true );
				return;
			}
		}

		TrySpeak( VoicePrefixesHurt, cooldown: 1.8f );
	}

	void PlayDeathSound()
	{
		var mount = BrutalLegendMount.Current;
		var sounds = _def?.Sounds;
		if ( mount is null || sounds is null )
			return;

		if ( !string.IsNullOrEmpty( sounds.DeathBank ) )
		{
			var sfxKey = mount.PickSfxKey( sounds.DeathBank, sounds.DeathPrefixes );
			if ( sfxKey is not null )
			{
				PlaySoundKey( sfxKey, WorldPosition + Vector3.Up * EyeHeight, 0.95f, 1f, true );
				return;
			}
		}

		TrySpeak( VoicePrefixesDeath, force: true );
	}

	void TrySpeak( string[] prefixes, bool force = false, float cooldown = 3.2f )
	{
		if ( !force && !NextVoiceTime )
			return;

		var mount = BrutalLegendMount.Current;
		var speakers = _def?.Sounds?.Speakers;
		if ( mount is null || speakers is null || speakers.Length == 0 )
			return;

		var key = mount.PickVoiceKey( speakers, prefixes );
		if ( key is null )
			return;

		NextVoiceTime = cooldown;
		PlaySoundKey( key, WorldPosition + Vector3.Up * EyeHeight, 1f, 1f, true );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlaySoundKey( string key, Vector3 pos, float volume, float pitch, bool isVoice )
	{
		if ( Application.IsHeadless || string.IsNullOrEmpty( key ) )
			return;

		var file = BrutalLegendMount.Current?.GetOrLoadSoundByKey( key );
		if ( file is null )
			return;

		if ( isVoice )
			_voiceHandle?.Stop();

		var handle = Sound.PlayFile( file, volume, pitch );
		if ( handle.IsValid() )
		{
			handle.Position = pos;
			handle.SpacialBlend = 1f;
			if ( isVoice )
				_voiceHandle = handle;
		}
	}

	void TriggerAction( string sequence, float duration )
	{
		ActionSequence = sequence;
		ActionSerial++;
		ActionLock = duration;
	}

	void FaceDirection( Vector3 flatDir )
	{
		if ( flatDir.LengthSquared < 1f )
			return;

		var desired = Rotation.LookAt( flatDir.Normal, Vector3.Up );
		WorldRotation = Rotation.Slerp( WorldRotation, desired, Math.Clamp( Time.Delta * 10f, 0f, 1f ) );
	}

	bool IsTargetValid( GameObject go )
	{
		if ( !go.IsValid() || go == GameObject )
			return false;

		if ( go.WorldPosition.Distance( WorldPosition ) > 2400f )
			return false;

		var dmg = go.GetComponentInParent<IDamageable>();
		if ( dmg is { MaxHealth: > 0, Health: <= 0 } )
			return false;

		return true;
	}

	void UpdateAnimation()
	{
		if ( !Renderer.IsValid() || Renderer.Model is null )
			return;

		Renderer.UseAnimGraph = false;
		Renderer.Sequence.Blending = true;

		if ( Dying )
		{
			if ( !string.IsNullOrEmpty( _deathAnim ) )
			{
				Renderer.Sequence.Looping = false;
				Renderer.Sequence.PlaybackRate = 1f;
				if ( Renderer.Sequence.Name != _deathAnim )
				{
					Renderer.Sequence.Name = _deathAnim;
					Renderer.Sequence.Time = 0f;
				}
			}
			return;
		}

		// Detect newly triggered one-shot action from host.
		if ( ActionSerial != _observedActionSerial )
		{
			_observedActionSerial = ActionSerial;
			if ( !string.IsNullOrEmpty( ActionSequence ) )
			{
				_playingAction = true;
				Renderer.Sequence.Looping = false;
				Renderer.Sequence.PlaybackRate = 1f;
				Renderer.Sequence.Name = ActionSequence;
				Renderer.Sequence.Time = 0f;
				_clientActionEnd = EstimateClipDuration( ActionSequence, 0.85f );
				return;
			}
		}

		if ( _playingAction )
		{
			if ( Renderer.Sequence.IsFinished || _clientActionEnd )
				_playingAction = false;
			else
				return;
		}

		float speed = Animation?.MoveVelocity.WithZ( 0 ).Length ?? 0f;
		string desired;
		float rate = 1f;

		if ( speed > WalkSpeed * 1.15f && !string.IsNullOrEmpty( _runAnim ) )
		{
			desired = _runAnim;
			rate = Math.Clamp( speed / MathF.Max( 1f, RunSpeed ), 0.65f, 1.5f );
		}
		else if ( speed > 14f && !string.IsNullOrEmpty( _walkAnim ?? _runAnim ) )
		{
			desired = _walkAnim ?? _runAnim;
			float refSpeed = _walkAnim is not null ? WalkSpeed : RunSpeed;
			rate = Math.Clamp( speed / MathF.Max( 1f, refSpeed ), 0.55f, 1.45f );
		}
		else
		{
			desired = _idleAnim;
			rate = 1f;
		}

		if ( !string.IsNullOrEmpty( desired ) )
		{
			Renderer.Sequence.Looping = true;
			Renderer.Sequence.PlaybackRate = rate;
			if ( Renderer.Sequence.Name != desired )
				Renderer.Sequence.Name = desired;
		}
	}

	float EstimateClipDuration( string seqName, float fallback )
	{
		if ( Renderer.IsValid() && Renderer.Sequence.Name == seqName && Renderer.Sequence.Duration > 0.05f )
			return Renderer.Sequence.Duration;

		return fallback;
	}

	void ResolveAnimations()
	{
		if ( !Renderer.IsValid() || Renderer.Model is null || Renderer.Model.AnimationCount <= 0 )
			return;

		var model = Renderer.Model;
		var available = new List<string>( model.AnimationCount );
		var byLower = new Dictionary<string, string>( StringComparer.OrdinalIgnoreCase );

		for ( int i = 0; i < model.AnimationCount; i++ )
		{
			var name = model.GetAnimationName( i );
			if ( string.IsNullOrEmpty( name ) ) continue;
			available.Add( name );
			byLower.TryAdd( name, name );
		}

		string Exact( string name ) =>
			!string.IsNullOrEmpty( name ) && byLower.TryGetValue( name, out var found ) ? found : null;

		string FirstMatch( params string[] needles )
		{
			foreach ( var n in needles )
			{
				if ( byLower.TryGetValue( n, out var exact ) )
					return exact;
			}
			foreach ( var n in needles )
			{
				foreach ( var a in available )
				{
					if ( a.Contains( n, StringComparison.OrdinalIgnoreCase ) )
						return a;
				}
			}
			return null;
		}

		var def = BrutalNpcCatalog.Find( NpcId );

		_idleAnim = Exact( def?.IdleAnim )
			?? FirstMatch( "action_breathe", "relaxed_breathe", "action_idle", "action_attack_idle", "breathe", "idle" )
			?? available[0];

		_runAnim = Exact( def?.RunAnim )
			?? FirstMatch( "action_run_forward", "relaxed_run_forward", "action_run", "relaxed_run", "run_forward", "run" );

		_walkAnim = Exact( def?.WalkAnim )
			?? FirstMatch( "action_walk_forward", "relaxed_walk_forward", "action_walk", "relaxed_walk", "walk_forward" )
			?? _runAnim;

		_deathAnim = Exact( def?.DeathAnim )
			?? FirstMatch( "action_death", "relaxed_death", "death" );

		_attackAnims.Clear();
		if ( def?.AttackAnims is not null )
		{
			foreach ( var a in def.AttackAnims )
			{
				if ( Exact( a ) is { } found )
					_attackAnims.Add( found );
			}
		}

		if ( _attackAnims.Count == 0 )
		{
			foreach ( var a in available )
			{
				if ( (a.Contains( "attack", StringComparison.OrdinalIgnoreCase )
					|| a.Contains( "melee", StringComparison.OrdinalIgnoreCase )
					|| a.Contains( "bite", StringComparison.OrdinalIgnoreCase )
					|| a.Contains( "swipe", StringComparison.OrdinalIgnoreCase ))
					&& !a.Contains( "idle", StringComparison.OrdinalIgnoreCase ) )
				{
					_attackAnims.Add( a );
					if ( _attackAnims.Count >= 4 ) break;
				}
			}
		}

		_flinchAnims.Clear();
		if ( def?.FlinchAnims is not null )
		{
			foreach ( var f in def.FlinchAnims )
			{
				if ( Exact( f ) is { } found )
					_flinchAnims.Add( found );
			}
		}

		if ( _flinchAnims.Count == 0 )
		{
			foreach ( var candidate in new[] { "action_flinch_backward", "action_flinch_forward", "relaxed_flinch_backward", "relaxed_flinch_forward", "relaxed_flinch" } )
			{
				if ( Exact( candidate ) is { } found )
					_flinchAnims.Add( found );
			}
		}

		_animsResolved = true;
	}
}

/// <summary>
/// Tracks a bone on a Brütal Legend <see cref="SkinnedModelRenderer"/>, either in bone-local
/// <c>AttachJoint</c> space (weapons) or in character bind-pose model space (rigid head/body accessories).
/// </summary>
[Library( "brutal_bone_attachment" )]
public sealed class BrutalBoneAttachment : Component
{
	[Property] public SkinnedModelRenderer Target { get; set; }
	[Property] public string BoneName { get; set; }
	[Property] public float AttachmentScale { get; set; } = 1f;
	[Property] public bool UseBindPoseOffset { get; set; }

	Transform _bindToLocal;
	bool _bindResolved;

	protected override void OnUpdate() => SyncToBone();
	protected override void OnPreRender() => SyncToBone();

	void SyncToBone()
	{
		if ( !Target.IsValid() || string.IsNullOrEmpty( BoneName ) )
			return;

		if ( !Target.TryGetBoneTransform( BoneName, out var bonePose ) )
			return;

		if ( UseBindPoseOffset )
		{
			if ( !_bindResolved )
			{
				if ( Target.Model?.Bones.GetBone( BoneName ) is { } bone )
				{
					// Bone.LocalTransform is already in model space; invert it so a bind-pose
					// mesh moves rigidly with the animated bone.
					_bindToLocal = bone.LocalTransform.ToLocal( global::Transform.Zero );
				}
				else
				{
					_bindToLocal = global::Transform.Zero;
				}
				_bindResolved = true;
			}

			var world = bonePose.ToWorld( _bindToLocal );
			WorldPosition = world.Position;
			WorldRotation = world.Rotation;
			WorldScale = Target.WorldScale * AttachmentScale;
			return;
		}

		WorldPosition = bonePose.Position;
		WorldRotation = bonePose.Rotation * BrutalLegendMount.ModelRotationInverse;
		WorldScale = Target.WorldScale * AttachmentScale;
	}
}
