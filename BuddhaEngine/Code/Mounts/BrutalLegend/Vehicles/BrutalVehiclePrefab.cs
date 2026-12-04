using System;

namespace BuddhaEngine.BrutalLegend;

/// <summary>
/// Builds a spawnable drivable Sandbox vehicle prefab for a <see cref="BrutalVehicleDefinition"/>.
/// Registered with the <c>item</c> tag so it appears under Entities -> Brütal Legend.
/// </summary>
sealed class BrutalVehiclePrefab( BrutalVehicleDefinition def ) : ResourceLoader<Mount>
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

		var accessoryModels = new List<Model>();
		if ( def.Accessories is { Length: > 0 } )
		{
			foreach ( var accPath in def.Accessories )
			{
				var fullAccPath = $"mount://{Host.Ident}/{accPath}.vmdl";
				var accLoader = Host.GetByPath( fullAccPath );
				var accModel = accLoader is not null
					? await accLoader.GetOrCreate() as Model
					: await Model.LoadAsync( fullAccPath );
				if ( accModel is not null && !accModel.IsError )
					accessoryModels.Add( accModel );
			}
		}

		var builder = new PrefabBuilder()
			.WithName( Path )
			.WithMetadata( "Title", def.Title )
			.WithMetadata( "Group", Host.Title )
			.WithMetadata( "PreviewModel", modelPath );

		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;

			var go = new GameObject( true, def.Title ) { NetworkMode = NetworkMode.Object };
			go.Tags.Add( "vehicle", "removable", "solid" );

			float scale = MathF.Max( 0.25f, def.Scale );

			// Place visual mesh & accessories on a scaled child so the root Rigidbody, BaseChair, and Player stay at 1:1 scale.
			var bodyGo = new GameObject( go, true, "Body" ) { LocalScale = Vector3.One * scale };
			var renderer = bodyGo.AddComponent<SkinnedModelRenderer>();
			renderer.Model = model;
			renderer.UseAnimGraph = false;
			renderer.CreateBoneObjects = true;

			for ( int ai = 0; ai < accessoryModels.Count; ai++ )
			{
				var accModel = accessoryModels[ai];
				var accGo = new GameObject( bodyGo, true, $"Accessory_{ai}" );
				if ( accModel.BoneCount > 0 )
				{
					var accSkinned = accGo.AddComponent<SkinnedModelRenderer>();
					accSkinned.Model = accModel;
					accSkinned.UseAnimGraph = false;
					accSkinned.BoneMergeTarget = renderer;
				}
				else
				{
					var accStatic = accGo.AddComponent<ModelRenderer>();
					accStatic.Model = accModel;
				}
			}

			// Chassis box collider lifted above wheel bottoms (using z >= 0 ground plane) so raycast suspension carries the weight.
			var rawBounds = model.Bounds;
			var scaledBounds = new BBox( rawBounds.Mins * scale, rawBounds.Maxs * scale );
			float groundZ = MathF.Max( 0f, scaledBounds.Mins.z );
			float wheelClearance = MathF.Min( def.WheelRadius * scale * 0.85f, scaledBounds.Size.z * 0.35f );
			var colMin = new Vector3( scaledBounds.Mins.x * 0.90f, scaledBounds.Mins.y * 0.85f, groundZ + wheelClearance );
			var colMax = new Vector3( scaledBounds.Maxs.x * 0.90f, scaledBounds.Maxs.y * 0.85f, scaledBounds.Maxs.z * 0.92f );
			var colBox = new BBox( colMin, colMax );

			var box = go.AddComponent<BoxCollider>();
			box.Center = colBox.Center;
			box.Scale = Vector3.Max( colBox.Size, new Vector3( 36f, 24f, 24f ) );

			var body = go.AddComponent<Rigidbody>();
			body.MassOverride = def.Mass;
			body.CollisionEventsEnabled = true;

			// Driver seat using native Sandbox.BaseChair at DriverAttach / Seat bone (scaled to match Body, minus Citizen's 29" pelvis offset).
			var seatGo = new GameObject( go, true, "DriverSeat" );
			var seatBone = model.Bones.GetBone( def.SeatBone ) ?? model.Bones.GetBone( "Seat" );
			const float CitizenSitPelvisOffset = 29f;
			if ( seatBone is not null )
			{
				seatGo.LocalPosition = (seatBone.LocalTransform.Position + def.SeatOffset) * scale + Vector3.Down * CitizenSitPelvisOffset;
			}
			else
			{
				seatGo.LocalPosition = new Vector3( scaledBounds.Center.x, scaledBounds.Center.y, groundZ + 4f ) + def.SeatOffset * scale;
			}

			var seat = seatGo.AddComponent<BaseChair>();
			seat.SeatPosition = seatGo;
			seat.SitPose = (BaseChair.AnimatorSitPose)1;
			seat.SitHeight = 0.5f;
			seat.EyePosition = new GameObject( seatGo, true, "Eye" ) { LocalPosition = new Vector3( 4f, 0f, 52f ) };
			seat.PitchRange = new Vector2( -45f, 45f );
			seat.YawRange = new Vector2( -135f, 135f );
			seat.ExitPoints = CreateExitPoints( go, scaledBounds );

			var vehicle = go.AddComponent<BrutalVehicle>();
			vehicle.VehicleId = def.Id;
			vehicle.Renderer = renderer;
			vehicle.Seat = seat;
		}

		return _prefab = builder.Create();
	}

	internal static GameObject[] CreateExitPoints( GameObject root, BBox bounds )
	{
		float sideY = MathF.Max( MathF.Abs( bounds.Mins.y ), MathF.Abs( bounds.Maxs.y ) ) + 30f;
		float halfLen = bounds.Size.x * 0.35f;
		float centerX = bounds.Center.x;
		float rearX = bounds.Mins.x - 36f;
		float frontX = bounds.Maxs.x + 36f;
		float groundZ = bounds.Mins.z + 12f;
		float roofZ = bounds.Maxs.z + 16f;

		Vector3[] offsets =
		[
			new( centerX, sideY, groundZ ),
			new( centerX, -sideY, groundZ ),
			new( centerX - halfLen, sideY, groundZ ),
			new( centerX - halfLen, -sideY, groundZ ),
			new( centerX + halfLen, sideY, groundZ ),
			new( centerX + halfLen, -sideY, groundZ ),
			new( rearX, 0f, groundZ ),
			new( frontX, 0f, groundZ ),
			new( centerX, 0f, roofZ ),
		];

		var points = new GameObject[offsets.Length];
		for ( int i = 0; i < offsets.Length; i++ )
		{
			points[i] = new GameObject( root, true, $"ExitPoint_{i}" )
			{
				LocalPosition = offsets[i]
			};
		}
		return points;
	}

	protected override void Shutdown() => PrefabBuilder.Destroy( _prefab );
}
