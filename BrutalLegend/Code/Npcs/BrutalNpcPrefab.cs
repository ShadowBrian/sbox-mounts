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

			var hull = new GameObject( go, true, "Collider" );
			hull.Tags.Add( "playercontroller" );
			var capsule = hull.AddComponent<CapsuleCollider>();
			capsule.Radius = def.CapsuleRadius;
			capsule.Start = Vector3.Up * def.CapsuleRadius;
			capsule.End = Vector3.Up * MathF.Max( def.CapsuleRadius + 4f, def.CapsuleHeight - def.CapsuleRadius );

			var body = go.AddComponent<Rigidbody>();
			body.MotionEnabled = false;
			body.EnableImpactDamage = false;
			body.CollisionEventsEnabled = true;
			body.Locking = new PhysicsLock { Pitch = true, Roll = true };

			var agent = go.AddComponent<NavMeshAgent>();
			agent.Radius = def.CapsuleRadius;
			agent.Height = def.CapsuleHeight;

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
			npc.EyeHeight = def.EyeHeight;
			npc.WalkSpeed = def.WalkSpeed;
			npc.RunSpeed = def.RunSpeed;
			npc.AttackDamage = def.AttackDamage;
			npc.AttackRange = def.AttackRange;
			npc.AttackCooldown = def.AttackCooldown;
			npc.HitDelayFraction = def.HitDelayFraction;
			npc.Renderer = renderer;
			npc.Animation = animation;
		}

		return _prefab = builder.Create();
	}

	protected override void Shutdown() => PrefabBuilder.Destroy( _prefab );
}
