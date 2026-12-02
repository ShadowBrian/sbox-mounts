using System;

namespace BrutalLegend;

/// <summary>
/// Builds a spawnable drivable Sandbox vehicle prefab for a <see cref="BrutalVehicleDefinition"/>.
/// Registered with the <c>item</c> tag so it appears under Entities -> Brütal Legend.
/// </summary>
sealed class BrutalVehiclePrefab( BrutalVehicleDefinition def ) : ResourceLoader<BrutalLegendMount>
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
			.WithMetadata( "PreviewModel", modelPath );

		using ( builder.Scope() )
		{
			Game.ActiveScene.Enabled = false;

			var go = new GameObject( true, def.Title ) { NetworkMode = NetworkMode.Object };
			go.Tags.Add( "vehicle", "removable", "solid" );

			var renderer = go.AddComponent<SkinnedModelRenderer>();
			renderer.Model = model;
			renderer.UseAnimGraph = false;
			renderer.CreateBoneObjects = true;

			// Chassis box collider lifted slightly above the wheel bottoms so raycast suspension carries the weight.
			var bounds = model.Bounds;
			float wheelClearance = MathF.Min( def.WheelRadius * 0.85f, bounds.Size.z * 0.35f );
			var colMin = new Vector3( bounds.Mins.x * 0.92f, bounds.Mins.y * 0.85f, bounds.Mins.z + wheelClearance );
			var colMax = new Vector3( bounds.Maxs.x * 0.92f, bounds.Maxs.y * 0.85f, bounds.Maxs.z * 0.92f );
			var colBox = new BBox( colMin, colMax );

			var box = go.AddComponent<BoxCollider>();
			box.Center = colBox.Center;
			box.Scale = Vector3.Max( colBox.Size, new Vector3( 36f, 24f, 24f ) );

			var body = go.AddComponent<Rigidbody>();
			body.MassOverride = def.Mass;
			body.CollisionEventsEnabled = true;

			// Driver seat using native Sandbox.BaseChair at DriverAttach / Seat bone.
			var seatGo = new GameObject( go, true, "DriverSeat" );
			var seatBone = model.Bones.GetBone( def.SeatBone ) ?? model.Bones.GetBone( "Seat" );
			if ( seatBone is not null )
			{
				seatGo.LocalPosition = seatBone.LocalTransform.Position + def.SeatOffset;
			}
			else
			{
				seatGo.LocalPosition = new Vector3( bounds.Center.x, bounds.Center.y, bounds.Mins.z + 32f ) + def.SeatOffset;
			}

			var seat = seatGo.AddComponent<BaseChair>();
			seat.SeatPosition = seatGo;
			seat.SitPose = (BaseChair.AnimatorSitPose)1;
			seat.SitHeight = 0.25f;
			seat.EyePosition = new GameObject( seatGo, true, "Eye" ) { LocalPosition = new Vector3( 0f, 0f, 36f ) };
			seat.PitchRange = new Vector2( -45f, 45f );
			seat.YawRange = new Vector2( -135f, 135f );

			var vehicle = go.AddComponent<BrutalVehicle>();
			vehicle.VehicleId = def.Id;
			vehicle.Renderer = renderer;
			vehicle.Seat = seat;
		}

		return _prefab = builder.Create();
	}

	protected override void Shutdown() => PrefabBuilder.Destroy( _prefab );
}
