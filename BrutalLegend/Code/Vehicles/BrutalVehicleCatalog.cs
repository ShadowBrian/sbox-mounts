using System;

namespace BrutalLegend;

public sealed record BrutalVehicleDefinition(
	string Id,
	string Title,
	string ModelPath,
	string[] WheelBones,
	bool[] SteerWheels,
	bool[] DriveWheels,
	string SeatBone = "DriverAttach",
	string SteeringWheelBone = "SteeringWheel",
	float Mass = 1400f,
	float MaxSpeed = 900f,
	float BoostSpeed = 1350f,
	float EngineForce = 750f,
	float MaxSteerAngle = 32f,
	float WheelRadius = 18f,
	float SuspensionRest = 12f,
	float SuspensionStiffness = 175f,
	float SuspensionDamping = 16f,
	float LateralGrip = 8.5f,
	bool IsTwoWheeler = false,
	Vector3 SeatOffset = default,
	string EngineBank = "A00_Deuce",
	string EngineLoopPrefix = "A_Deuce_EngineLoop_Idle",
	string BoostBank = "A00_Deuce",
	string BoostLoopPrefix = "A_Deuce_Boost_Loop"
);

/// <summary>
/// Curated roster of drivable Brütal Legend vehicles across Ironheade, Drowning Doom, and Tainted Coil.
/// </summary>
public static class BrutalVehicleCatalog
{
	static readonly string[] FourWheels = ["Lf_Fr_Wheel", "Rt_Fr_Wheel", "Lf_Bk_Wheel", "Rt_Bk_Wheel"];
	static readonly bool[] FourSteer = [true, true, false, false];
	static readonly bool[] FourDriveAwd = [true, true, true, true];

	static readonly string[] TrikeWheels = ["Fr_Wheel", "Lf_Bk_Wheel", "Rt_Bk_Wheel"];
	static readonly bool[] TrikeSteer = [true, false, false];
	static readonly bool[] TrikeDrive = [false, true, true];

	static readonly string[] BikeWheels = ["Fr_Wheel", "Bk_Wheel"];
	static readonly bool[] BikeSteer = [true, false];
	static readonly bool[] BikeDrive = [false, true];

	public static readonly BrutalVehicleDefinition[] All =
	[
		new(
			Id: "deuce",
			Title: "The Deuce (Druid Plow)",
			ModelPath: "vehicles/deuce/rig/deuce",
			WheelBones: FourWheels, SteerWheels: FourSteer, DriveWheels: FourDriveAwd,
			Mass: 1350f, MaxSpeed: 1000f, BoostSpeed: 1500f, EngineForce: 900f,
			MaxSteerAngle: 34f, WheelRadius: 19f, SuspensionRest: 14f,
			EngineBank: "A00_Deuce", EngineLoopPrefix: "A_Deuce_EngineLoop_Idle",
			BoostBank: "A00_Deuce", BoostLoopPrefix: "A_Deuce_Boost_Loop"
		),
		new(
			Id: "fire_baron_chopper",
			Title: "Fire Baron's Chopper",
			ModelPath: "vehicles/a15_chopper/rig/a15_chopper",
			WheelBones: BikeWheels, SteerWheels: BikeSteer, DriveWheels: BikeDrive,
			SteeringWheelBone: null,
			Mass: 650f, MaxSpeed: 1050f, BoostSpeed: 1550f, EngineForce: 950f,
			MaxSteerAngle: 36f, WheelRadius: 17f, SuspensionRest: 10f,
			SuspensionStiffness: 195f, SuspensionDamping: 18f, LateralGrip: 9.5f,
			IsTwoWheeler: true,
			EngineBank: "A15_Chopper", EngineLoopPrefix: "Idle_Loop",
			BoostBank: "A00_Deuce", BoostLoopPrefix: "A_Deuce_Boost_Loop"
		),
		new(
			Id: "kill_master_trike",
			Title: "Kill Master's Trike",
			ModelPath: "vehicles/a10_trike/rig/a10_trike",
			WheelBones: TrikeWheels, SteerWheels: TrikeSteer, DriveWheels: TrikeDrive,
			SteeringWheelBone: null,
			Mass: 950f, MaxSpeed: 920f, BoostSpeed: 1350f, EngineForce: 820f,
			MaxSteerAngle: 35f, WheelRadius: 18f, SuspensionRest: 13f,
			EngineBank: "A10_Trike", EngineLoopPrefix: "A10_Trike_engine_tail_loop",
			BoostBank: "A00_Deuce", BoostLoopPrefix: "A_Deuce_Boost_Loop"
		),
		new(
			Id: "glam_trike",
			Title: "Lionwhyte Glam Trike",
			ModelPath: "vehicles/l10_trike/rig/l10_trike",
			WheelBones: TrikeWheels, SteerWheels: TrikeSteer, DriveWheels: TrikeDrive,
			SteeringWheelBone: null,
			Mass: 950f, MaxSpeed: 940f, BoostSpeed: 1380f, EngineForce: 840f,
			MaxSteerAngle: 35f, WheelRadius: 18f, SuspensionRest: 13f,
			EngineBank: "A10_Trike", EngineLoopPrefix: "A10_Trike_engine_tail_loop",
			BoostBank: "A00_Deuce", BoostLoopPrefix: "A_Deuce_Boost_Loop"
		),
		new(
			Id: "headsplitter",
			Title: "Headsplitter",
			ModelPath: "vehicles/a06_ballista/rig/a06_ballista",
			WheelBones: FourWheels, SteerWheels: FourSteer, DriveWheels: FourDriveAwd,
			Mass: 1750f, MaxSpeed: 840f, BoostSpeed: 1220f, EngineForce: 760f,
			MaxSteerAngle: 30f, WheelRadius: 21f, SuspensionRest: 15f
		),
		new(
			Id: "tour_bus",
			Title: "Ironheade Tour Bus",
			ModelPath: "vehicles/a12_bus/rig/a12_bus",
			WheelBones: FourWheels, SteerWheels: FourSteer, DriveWheels: FourDriveAwd,
			SeatBone: "Chassis",
			Mass: 2800f, MaxSpeed: 760f, BoostSpeed: 1100f, EngineForce: 680f,
			MaxSteerAngle: 28f, WheelRadius: 24f, SuspensionRest: 18f,
			SeatOffset: new Vector3( 72f, 20f, 44f )
		),
		new(
			Id: "rock_crusher",
			Title: "Rock Crusher",
			ModelPath: "vehicles/a11_stage_unit/rig/a11_stage_unit",
			WheelBones: FourWheels, SteerWheels: FourSteer, DriveWheels: FourDriveAwd,
			Mass: 3200f, MaxSpeed: 720f, BoostSpeed: 1050f, EngineForce: 660f,
			MaxSteerAngle: 26f, WheelRadius: 28f, SuspensionRest: 20f
		),
		new(
			Id: "ophelia_hearse",
			Title: "Ophelia's Hearse",
			ModelPath: "vehicles/b19_avatarcar/rig/b19_avatarcar",
			WheelBones: FourWheels, SteerWheels: FourSteer, DriveWheels: FourDriveAwd,
			Mass: 1450f, MaxSpeed: 980f, BoostSpeed: 1460f, EngineForce: 880f,
			MaxSteerAngle: 34f, WheelRadius: 19f, SuspensionRest: 14f
		),
		new(
			Id: "doviculus_chariot",
			Title: "Doviculus's Chariot",
			ModelPath: "vehicles/d25_avatarcar/rig/d25_avatarcar",
			WheelBones: FourWheels, SteerWheels: FourSteer, DriveWheels: FourDriveAwd,
			SteeringWheelBone: null,
			Mass: 1550f, MaxSpeed: 980f, BoostSpeed: 1460f, EngineForce: 880f,
			MaxSteerAngle: 33f, WheelRadius: 21f, SuspensionRest: 15f
		),
		new(
			Id: "tainted_coil_bike",
			Title: "Tainted Coil Bike",
			ModelPath: "vehicles/d28_fast/rig/d28_fast",
			WheelBones: BikeWheels, SteerWheels: BikeSteer, DriveWheels: BikeDrive,
			SteeringWheelBone: null,
			Mass: 680f, MaxSpeed: 1060f, BoostSpeed: 1560f, EngineForce: 960f,
			MaxSteerAngle: 36f, WheelRadius: 17f, SuspensionRest: 10f,
			SuspensionStiffness: 195f, SuspensionDamping: 18f, LateralGrip: 9.5f,
			IsTwoWheeler: true,
			EngineBank: "A15_Chopper", EngineLoopPrefix: "Idle_Loop",
			BoostBank: "A00_Deuce", BoostLoopPrefix: "A_Deuce_Boost_Loop"
		),
	];

	static readonly Dictionary<string, BrutalVehicleDefinition> ById = All.ToDictionary( x => x.Id, StringComparer.OrdinalIgnoreCase );

	public static BrutalVehicleDefinition Find( string id ) =>
		!string.IsNullOrEmpty( id ) && ById.TryGetValue( id, out var def ) ? def : null;
}
