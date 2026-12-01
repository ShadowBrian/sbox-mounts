using Sandbox.Animation;

namespace Source1;

internal static class HumanHoldGraph
{
	internal static Graph Build( Model donor, string idleName, string crouch, string shot, string load, bool aimed,
		string weaponBone = null, string crouchShot = null, string crouchLoad = null, SourceAnimations source = null, string lowerIdle = null, string lowerCrouch = null, bool invertAim = false )
	{
		var human = Skeleton.Load( "models/citizen_human/animgraphs/human.skel" );
		var sequences = ModelSequences.Of( donor );
		var clips = donor.AnimationClips();
		if ( !clips.TryGetValue( idleName, out var idle ) ) return null;

		var retarget = new HumanHoldRetarget( clips.Skeleton, human, weaponBone );
		var builder = Graph.Builder.WithSkeleton( human );
		var attack = builder.BoolParameter( "b_attack" );
		var reload = builder.BoolParameter( "b_reload" );
		var duck = builder.FloatParameter( "duck", 0, 1 );
		var yaw = builder.FloatParameter( "aim_body_yaw", -180, 180 );
		var pitch = builder.FloatParameter( "aim_body_pitch", -90, 90 );
		var gridPitch = invertAim ? builder.Negate( pitch ) : pitch;
		var gridYaw = invertAim ? builder.Negate( yaw ) : yaw;
		var machine = builder.StateMachine();
		Clip Compose( string stance, string action = null, Dictionary<string, float> angles = null )
		{
			if ( source is null ) return clips[action ?? stance];
			var lower = stance == crouch ? lowerCrouch : lowerIdle;
			string[] stack = lower is null ? [stance] : [lower, stance];
			if ( action is not null ) stack = [.. stack, action];
			var clip = source.Clips[action ?? stance];
			var baked = source.BakeStack( stack, angles ?? [], angles is null ? clip.FrameCount : 1 );
			return ClipLoader.BuildClip( clips.Skeleton, source, baked, clip.FrameRate, false );
		}
		idle = Compose( idleName );
		var neutral = retarget.BakePose( idle );

		GraphBuilder.Node Hold( string name )
		{
			var raw = source is not null ? (name == idleName ? idle : Compose( name )) :
				clips.TryGetValue( SourceAnimations.UnlayeredClip( name ), out var unlayered ) ? unlayered : clips[name];
			var held = raw == idle ? neutral : retarget.BakePose( raw );
			var layers = builder.Layers( builder.Clip( held, new() { Looping = true, SampleRootMotion = false } ) );
			foreach ( var companion in sequences.Get( name ).AdditiveLayers )
			{
				var grid = sequences.Get( companion );
				if ( grid is not { Delta: true, BlendGrid.Length: > 0 } || grid.BlendAxes.Any( axis => axis.Parameter is not ("aim_pitch" or "aim_yaw" or "body_pitch" or "body_yaw") ) )
					continue;
				GraphBuilder.Node Sample( string cell )
				{
					var sample = clips[cell];
					if ( source is not null )
					{
						var index = System.Array.IndexOf( grid.BlendGrid, cell );
						var angles = new Dictionary<string, float>();
						foreach ( var axis in grid.BlendAxes )
						{
							angles[axis.Parameter] = axis.Positions[index % axis.Positions.Length];
							index /= axis.Positions.Length;
						}
						sample = Compose( name, angles: angles );
					}
					return builder.Pose( retarget.BakePose( sample, raw, held ), new GraphBuilder.PoseSettings() );
				}
				var aim = SourceBlendGrid.Build( builder, grid, axis => axis.Parameter is "aim_pitch" or "body_pitch" ? gridPitch : gridYaw,
					Sample );
				layers.AddLayer( aim, new() { BlendMode = GraphBuilder.LayerBlendMode.Additive } );
			}
			return layers;
		}

		var standing = Hold( idleName );
		var pose = clips.ContainsKey( crouch ) ? builder.Blend( standing, Hold( crouch ), duck ) : standing;
		if ( aimed )
		{
			// Express the standing weapon's forward direction in the animated hold frame.
			var rotation = Rotation.Identity;
			for ( int bone = human.Bones.First( b => b.Name == "hold_R" ).Index; bone >= 0; bone = human.Bones[bone].ParentIndex )
				rotation = neutral.GetLocalTransform( 0, bone ).Rotation * rotation;
			pose = builder.LookAt( pose, pitch, yaw, new()
			{
				ReferenceBone = "hold_R", ReferenceRotation = rotation.Inverse, PitchLimit = 90, YawLimit = 180,
				Bones = [new( "spine_2", 1 ), new( "spine_1", 0.6f ), new( "spine_0", 0.3f )]
			} );
		}
		var off = machine.AddOffState();
		var fade = new GraphBuilder.TransitionSettings { Duration = 0.08f, CanBeForced = true };

		GraphBuilder.StateMachineBuilder.State Gesture( string sequence, string crouched, GraphBuilder.Node trigger )
		{
			if ( !clips.TryGetValue( sequence, out var clip ) ) return off;
			GraphBuilder.Node Play( Clip action, Clip rest, Clip reference ) =>
				builder.Clip( retarget.BakePose( action, rest, reference ), new() { ResetTime = trigger, SampleRootMotion = false } );
			var node = Play( source is null ? clip : Compose( idleName, sequence ), idle, neutral );
			if ( crouched != sequence && clips.TryGetValue( crouched, out var gesture ) && clips.TryGetValue( crouch, out var rest ) )
			{
				rest = Compose( crouch );
				node = builder.Blend( node, Play( source is null ? gesture : Compose( crouch, crouched ), rest, retarget.BakePose( rest ) ), duck );
			}
			var state = machine.AddState( node );
			machine.AddTransition( off, state, trigger, fade );
			machine.AddTransition( state, off, machine.Completed( state, fade.Duration ), fade );
			return state;
		}

		var firing = Gesture( shot, crouchShot, attack );
		var loading = Gesture( load, crouchLoad, reload );
		if ( firing != off && loading != off )
		{
			machine.AddTransition( firing, loading, reload, fade );
			machine.AddTransition( loading, firing, attack, fade );
		}
		// Blend gestures within the hold so their transitions leave the player's locomotion mask intact.
		var layers = builder.Layers( pose ).AddLayer( machine, new() { BlendMode = GraphBuilder.LayerBlendMode.Additive } );
		var grip = builder.TwoBoneIK( layers, "hand_L", builder.BoneTarget( "hand_L_to_R_ikrule" ),
			new() { WorldSpace = false, BlendTime = 0 } );
		return builder.Create( grip );
	}
}
