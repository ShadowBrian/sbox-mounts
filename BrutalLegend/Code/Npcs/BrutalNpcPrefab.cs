using System;
using Sandbox.Npcs.Layers;

namespace BrutalLegend;

/// <summary>
/// Builds a spawnable Sandbox NPC prefab for a <see cref="BrutalNpcDefinition"/>.
/// </summary>
sealed class BrutalNpcPrefab( BrutalNpcDefinition def ) : ResourceLoader<BrutalLegendMount>
{
	PrefabFile _prefab;

	protected override async Task<object> LoadAsync()
	{
		var modelPath = $"mount://{Host.Ident}/{def.ModelPath}.vmdl";
		var loader = Host.GetByPath( modelPath );
		var model = loader is not null
			? await loader.GetOrCreate() as Model
			: await Model.LoadAsync( modelPath );

		if ( model is null || model.IsError )
			return null;

		var builder = new PrefabBuilder()
			.WithName( Path )
			.WithMetadata( "Title", def.Title )
			.WithMetadata( "Group", Host.Title )
			.WithMetadata( "PreviewModel", modelPath )
			.WithMetadata( "PreviewSequence", def.PreviewSequence );

		List<(BrutalNpcAttachment Spec, Model Model)> attachments = null;
		if ( def.Attachments is { Length: > 0 } )
		{
			attachments = [];
			foreach ( var spec in def.Attachments )
			{
				var attPath = $"mount://{Host.Ident}/{spec.ModelPath}.vmdl";
				var attLoader = Host.GetByPath( attPath );
				var attModel = attLoader is not null
					? await attLoader.GetOrCreate() as Model
					: await Model.LoadAsync( attPath );

				if ( attModel is not null && !attModel.IsError )
					attachments.Add( (spec, attModel) );
			}
		}

		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;

			var go = new GameObject( true, def.Title ) { NetworkMode = NetworkMode.Object };
			go.Tags.Add( "npc", "removable", BrutalFactions.ToFactionId( def.Faction ) );

			float groundLift = model.Bounds.Mins.z < -0.5f ? -model.Bounds.Mins.z : 0f;
			var visual = new GameObject( go, true, "Model" ) { LocalPosition = Vector3.Up * groundLift };
			var renderer = visual.AddComponent<SkinnedModelRenderer>();
			renderer.Model = model;
			renderer.UseAnimGraph = false;
			renderer.Sequence.Blending = true;

			if ( BrutalHairPhysics.HasHairChains( model ) )
			{
				renderer.CreateBoneObjects = true;
				var hair = go.AddComponent<BrutalHairPhysics>();
				hair.Renderer = renderer;
			}

			if ( attachments is not null )
			{
				foreach ( var (spec, attModel) in attachments )
				{
					if ( spec.BoneMerge )
					{
						var mergedGo = new GameObject( visual, true, $"Merged_{System.IO.Path.GetFileName( spec.ModelPath )}" );
						var mergedRenderer = mergedGo.AddComponent<SkinnedModelRenderer>();
						mergedRenderer.Model = attModel;
						mergedRenderer.BoneMergeTarget = renderer;
						mergedRenderer.UseAnimGraph = false;
						continue;
					}

					var bone = model.Bones.GetBone( spec.BoneName );
					if ( bone is null )
						continue;

					var attGo = new GameObject( go, true, $"Attach_{spec.BoneName}" );
					if ( spec.UseBindPoseOffset )
					{
						attGo.LocalPosition = Vector3.Up * groundLift;
					}
					else
					{
						var bind = bone.LocalTransform;
						attGo.LocalPosition = bind.Position + Vector3.Up * groundLift;
						attGo.LocalRotation = bind.Rotation * BrutalLegendMount.ModelRotationInverse;
					}
					attGo.LocalScale = Vector3.One * spec.Scale;

					var attRenderer = attGo.AddComponent<ModelRenderer>();
					attRenderer.Model = attModel;

					var tracker = attGo.AddComponent<BrutalBoneAttachment>();
					tracker.Target = renderer;
					tracker.BoneName = spec.BoneName;
					tracker.AttachmentScale = spec.Scale;
					tracker.UseBindPoseOffset = spec.UseBindPoseOffset;
				}
			}

			go.AddComponent<ModelHitboxes>().Renderer = renderer;

			// Derive collision hull from actual model bounds so giant NPCs (Hextadon, Bleeding Death,
			// Queen Spider, Warfather, Tollusk, Doviculus, etc.) get accurate physics boxes.
			var bounds = model.Bounds;
			float height = bounds.Size.z > 8f
				? Math.Clamp( bounds.Size.z, MathF.Min( def.CapsuleHeight, 32f ), 360f )
				: def.CapsuleHeight;
			float depth = bounds.Size.x;
			float span = bounds.Size.y;
			bool isWideBeast = !def.ModelPath.Contains( "/bipeds/", StringComparison.OrdinalIgnoreCase )
				&& (depth > height * 1.1f || span > height * 1.1f);

			float radius;
			var hull = new GameObject( go, true, "Collider" );
			hull.Tags.Add( "playercontroller" );

			if ( isWideBeast )
			{
				// Quadrupeds and spiders are longer/wider than they are tall: use a snug BoxCollider.
				var boxSize = new Vector3(
					Math.Clamp( depth * 0.82f, def.CapsuleRadius * 2f, 320f ),
					Math.Clamp( span * 0.72f, def.CapsuleRadius * 2f, 320f ),
					Math.Clamp( height * 0.90f, 24f, 320f ) );
				var box = hull.AddComponent<BoxCollider>();
				box.Center = new Vector3( bounds.Center.x, bounds.Center.y, MathF.Max( boxSize.z * 0.5f, bounds.Center.z + groundLift ) );
				box.Scale = boxSize;
				radius = Math.Clamp( MathF.Max( boxSize.x, boxSize.y ) * 0.42f, def.CapsuleRadius, 128f );
			}
			else
			{
				// Bipeds: derive torso width from depth (X) and height rather than T-pose arm span (Y).
				float torsoWidth = MathF.Max( depth * 0.95f, height * 0.36f );
				if ( span > 1f )
					torsoWidth = MathF.Min( torsoWidth, MathF.Max( depth * 0.95f, span * 0.55f ) );
				radius = Math.Clamp( torsoWidth * 0.5f, def.CapsuleRadius, 96f );

				var capsule = hull.AddComponent<CapsuleCollider>();
				capsule.Radius = radius;
				capsule.Start = Vector3.Up * radius;
				capsule.End = Vector3.Up * MathF.Max( radius + 4f, height - radius );
			}

			var body = go.AddComponent<Rigidbody>();
			body.MotionEnabled = false;
			body.EnableImpactDamage = false;
			body.CollisionEventsEnabled = true;
			body.AngularDamping = 2f;
			body.LinearDamping = 0.5f;
			body.Locking = new PhysicsLock { Pitch = true, Roll = true };

			var agent = go.AddComponent<NavMeshAgent>();
			agent.Radius = radius;
			agent.Height = height;
			agent.Acceleration = 2000f;
			agent.MaxSpeed = def.RunSpeed;

			var navigation = go.AddComponent<NavigationLayer>();
			navigation.MovementMode = NavigationLayer.MovementModes.Kinematic;
			navigation.WalkSpeed = def.WalkSpeed;
			navigation.RunSpeed = def.RunSpeed;

			go.AddComponent<SensesLayer>();

			var animation = go.AddComponent<AnimationLayer>();
			animation.EnableFootstepSounds = false;

			var npc = go.AddComponent<BrutalNpc>();
			npc.NpcId = def.Id;
			npc.DisplayName = def.Title;
			npc.Faction = BrutalFactions.ToFactionId( def.Faction );
			npc.MaxHealth = def.MaxHealth;
			npc.Health = def.MaxHealth;
			npc.EyeHeight = MathF.Max( def.EyeHeight, height * 0.80f );
			npc.WalkSpeed = def.WalkSpeed;
			npc.RunSpeed = def.RunSpeed;
			npc.AttackDamage = def.AttackDamage;
			npc.AttackRange = MathF.Max( def.AttackRange, radius + 54f );
			npc.AttackCooldown = def.AttackCooldown;
			npc.HitDelayFraction = def.HitDelayFraction;
			npc.Renderer = renderer;
			npc.Animation = animation;
		}

		return _prefab = builder.Create();
	}

	protected override void Shutdown() => PrefabBuilder.Destroy( _prefab );
}
