using System;

namespace BuddhaEngine.BrutalLegend;

public sealed record BrutalVehicleDefinition(
	string Id,
	string Title,
	string ModelPath,
	string[] WheelBones,
	bool[] SteerWheels,
	bool[] DriveWheels,
	string SeatBone = "DriverAttach",
	string SteeringWheelBone = "SteeringWheel",
	string HandlebarBone = null,
	string GrinderBone = null,
	float Scale = 0.72f,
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
	Vector3 HandTargetOffset = default,
	float HandHalfWidth = 0f,
	Vector3 FootTargetOffset = default,
	float FootHalfWidth = 0f,
	float DriverTilt = 10f,
	string EngineBank = "A00_Deuce",
	string EngineLoopPrefix = "A_Deuce_EngineLoop_Idle",
	string BoostBank = "A00_Deuce",
	string BoostLoopPrefix = "A_Deuce_Boost_Loop",
	string StartBank = "FactionA_Vehicles_RSX",
	string StartPrefix = "A_Deuce_Engine_Start",
	string StopBank = "FactionA_Vehicles_RSX",
	string StopPrefix = "A_Deuce_Engine_Off",
	string[] Accessories = null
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

	[SkipHotload]
	public static readonly BrutalVehicleDefinition[] All =
	[
		new(
			Id: "deuce",
			Title: "The Deuce (Druid Plow)",
			ModelPath: "vehicles/deuce/rig/deuce",
			WheelBones: FourWheels, SteerWheels: FourSteer, DriveWheels: FourDriveAwd,
			Mass: 1350f, MaxSpeed: 1000f, BoostSpeed: 1500f, EngineForce: 900f,
			MaxSteerAngle: 34f, WheelRadius: 19f, SuspensionRest: 14f,
			SeatOffset: new Vector3( 12f, 0f, -2.5f ),
			HandTargetOffset: new Vector3( -3.5f, 0f, 0f ), HandHalfWidth: 7.5f,
			FootTargetOffset: new Vector3( 26f, 0f, 12f ), FootHalfWidth: 6.5f,
			DriverTilt: 12f,
			EngineBank: "A00_Deuce", EngineLoopPrefix: "A_Deuce_EngineLoop_Idle",
			BoostBank: "A00_Deuce", BoostLoopPrefix: "A_Deuce_Boost_Loop",
			StartBank: "FactionA_Vehicles_RSX", StartPrefix: "A_Deuce_Engine_Start",
			StopBank: "FactionA_Vehicles_RSX", StopPrefix: "A_Deuce_Engine_Off"
		),
		new(
			Id: "fire_baron_chopper",
			Title: "Fire Baron's Chopper",
			ModelPath: "vehicles/a15_chopper/rig/a15_chopper",
			WheelBones: BikeWheels, SteerWheels: BikeSteer, DriveWheels: BikeDrive,
			SteeringWheelBone: null, HandlebarBone: "Handlebars",
			Mass: 650f, MaxSpeed: 1050f, BoostSpeed: 1550f, EngineForce: 950f,
			MaxSteerAngle: 36f, WheelRadius: 17f, SuspensionRest: 10f,
			SuspensionStiffness: 195f, SuspensionDamping: 25f, LateralGrip: 11f,
			IsTwoWheeler: true,
			SeatOffset: new Vector3( 2f, 0f, 8f ),
			HandTargetOffset: new Vector3( 10f, 0f, 58f ), HandHalfWidth: 24.5f,
			FootTargetOffset: new Vector3( 32f, 0f, 12f ), FootHalfWidth: 15f,
			DriverTilt: 12f,
			EngineBank: "A15_Chopper", EngineLoopPrefix: "Idle_Loop",
			BoostBank: "A15_Chopper", BoostLoopPrefix: "Gear_Four_4",
			StartBank: "FactionA_Vehicles_RSX", StartPrefix: "Engine_Start",
			StopBank: "FactionA_Vehicles_RSX", StopPrefix: "Engine_Stop",
			Accessories: ["vehicles/a15_chopper/rig/accessories/halfordhandlebars", "vehicles/a15_chopper/model/accessories/halfordseat"]
		),
		new(
			Id: "kill_master_trike",
			Title: "Kill Master's Trike",
			ModelPath: "vehicles/a10_trike/rig/a10_trike",
			WheelBones: TrikeWheels, SteerWheels: TrikeSteer, DriveWheels: TrikeDrive,
			SteeringWheelBone: null, HandlebarBone: "Handlebars",
			Mass: 950f, MaxSpeed: 920f, BoostSpeed: 1350f, EngineForce: 820f,
			MaxSteerAngle: 35f, WheelRadius: 18f, SuspensionRest: 13f,
			SeatOffset: new Vector3( 8.98f, 0f, 2f ),
			HandTargetOffset: new Vector3( 8f, 0f, 55f ), HandHalfWidth: 26.5f,
			FootTargetOffset: new Vector3( 25f, 0f, 11f ), FootHalfWidth: 15f,
			DriverTilt: 10f,
			EngineBank: "FactionA_Vehicles_RSX", EngineLoopPrefix: "A10_Trike_engine_idle_loop",
			BoostBank: "A10_Trike", BoostLoopPrefix: "A10_Trike_engine_accelerate",
			StartBank: "FactionA_Vehicles_RSX", StartPrefix: "A10_Trike_coop_get_on",
			StopBank: "FactionA_Vehicles_RSX", StopPrefix: "A10_Trike_coop_get_off"
		),
		new(
			Id: "glam_trike",
			Title: "Lionwhyte Glam Trike",
			ModelPath: "vehicles/l10_trike/rig/l10_trike",
			WheelBones: TrikeWheels, SteerWheels: TrikeSteer, DriveWheels: TrikeDrive,
			SteeringWheelBone: null, HandlebarBone: "Handlebars",
			Mass: 950f, MaxSpeed: 940f, BoostSpeed: 1380f, EngineForce: 840f,
			MaxSteerAngle: 35f, WheelRadius: 18f, SuspensionRest: 13f,
			SeatOffset: new Vector3( 8.98f, 0f, 2f ),
			HandTargetOffset: new Vector3( 8f, 0f, 55f ), HandHalfWidth: 26.5f,
			FootTargetOffset: new Vector3( 25f, 0f, 11f ), FootHalfWidth: 15f,
			DriverTilt: 10f,
			EngineBank: "FactionA_Vehicles_RSX", EngineLoopPrefix: "A10_Trike_engine_idle_loop",
			BoostBank: "A10_Trike", BoostLoopPrefix: "A10_Trike_engine_accelerate",
			StartBank: "FactionA_Vehicles_RSX", StartPrefix: "A10_Trike_coop_get_on",
			StopBank: "FactionA_Vehicles_RSX", StopPrefix: "A10_Trike_coop_get_off"
		),
		new(
			Id: "headsplitter",
			Title: "Headsplitter",
			ModelPath: "vehicles/a06_ballista/rig/a06_ballista",
			WheelBones: FourWheels, SteerWheels: FourSteer, DriveWheels: FourDriveAwd,
			Scale: 0.65f,
			Mass: 1750f, MaxSpeed: 840f, BoostSpeed: 1220f, EngineForce: 760f,
			MaxSteerAngle: 30f, WheelRadius: 21f, SuspensionRest: 15f,
			SeatOffset: new Vector3( 6f, 0f, 0f ),
			HandTargetOffset: new Vector3( -3f, 0f, 0f ), HandHalfWidth: 7.5f,
			FootTargetOffset: new Vector3( 24f, 0f, 10f ), FootHalfWidth: 6.5f,
			EngineBank: "A06_Ballista", EngineLoopPrefix: "Ballista_Idle",
			BoostBank: "A06_Ballista", BoostLoopPrefix: "Gear_Three_9",
			StartBank: "FactionA_Vehicles_RSX", StartPrefix: "A06_Ballista_coop_get_on",
			StopBank: "FactionA_Vehicles_RSX", StopPrefix: "A06_Ballista_coop_get_off"
		),
		new(
			Id: "tour_bus",
			Title: "Ironheade Tour Bus",
			ModelPath: "vehicles/a12_bus/rig/a12_bus",
			WheelBones: FourWheels, SteerWheels: FourSteer, DriveWheels: FourDriveAwd,
			SeatBone: "Chassis",
			Scale: 0.60f,
			Mass: 2800f, MaxSpeed: 760f, BoostSpeed: 1100f, EngineForce: 680f,
			MaxSteerAngle: 28f, WheelRadius: 24f, SuspensionRest: 18f,
			SeatOffset: new Vector3( 352f, 30f, 102f ),
			HandTargetOffset: new Vector3( -3f, 0f, 0f ), HandHalfWidth: 9f,
			FootTargetOffset: new Vector3( 24f, 0f, 10f ), FootHalfWidth: 7f,
			EngineBank: "A11_Stage", EngineLoopPrefix: "A11_Stage_engine_Idle",
			BoostBank: "A11_Stage", BoostLoopPrefix: "A11_Stage_engine_accelerate",
			StartBank: "Cutscenes_P1_075", StartPrefix: "P1_075_BHOR_BusStarts",
			StopBank: "FactionA_Vehicles_RSX", StopPrefix: "Engine_Stop"
		),
		new(
			Id: "rock_crusher",
			Title: "Rock Crusher",
			ModelPath: "vehicles/a11_stage_unit/rig/a11_stage_unit",
			WheelBones: FourWheels, SteerWheels: FourSteer, DriveWheels: FourDriveAwd,
			GrinderBone: "Grinder",
			Scale: 0.55f,
			Mass: 3200f, MaxSpeed: 720f, BoostSpeed: 1050f, EngineForce: 780f,
			MaxSteerAngle: 26f, WheelRadius: 45f, SuspensionRest: 22f,
			SeatOffset: new Vector3( 1.7f, 0f, -85.3f ),
			HandTargetOffset: new Vector3( -3f, 0f, 0f ), HandHalfWidth: 8f,
			FootTargetOffset: new Vector3( 24f, 0f, 10f ), FootHalfWidth: 7f,
			EngineBank: "A11_Stage", EngineLoopPrefix: "A11_Stage_engine_Idle",
			BoostBank: "A11_Stage", BoostLoopPrefix: "A11_Stage_engine_accelerate",
			StartBank: "FactionA_Vehicles_RSX", StartPrefix: "A11_Stage_coop_get_on",
			StopBank: "FactionA_Vehicles_RSX", StopPrefix: "A11_Stage_coop_get_off"
		),
		new(
			Id: "ophelia_hearse",
			Title: "Ophelia's Hearse",
			ModelPath: "vehicles/b19_avatarcar/rig/b19_avatarcar",
			WheelBones: FourWheels, SteerWheels: FourSteer, DriveWheels: FourDriveAwd,
			Mass: 1450f, MaxSpeed: 980f, BoostSpeed: 1460f, EngineForce: 880f,
			MaxSteerAngle: 34f, WheelRadius: 19f, SuspensionRest: 14f,
			SeatOffset: new Vector3( -15.4f, 0f, 12.4f ),
			HandTargetOffset: new Vector3( -3f, 0f, 0f ), HandHalfWidth: 7.5f,
			FootTargetOffset: new Vector3( 24f, 0f, 10f ), FootHalfWidth: 6.5f,
			EngineBank: "B19_Hearse", EngineLoopPrefix: "B19_engine_idle",
			BoostBank: "B19_Hearse", BoostLoopPrefix: "B19_Boost_Loop",
			StartBank: "FactionB_Vehicles_RSX", StartPrefix: "B19_Engine_Start",
			StopBank: "FactionB_Vehicles_RSX", StopPrefix: "B19_Engine_Off"
		),
		new(
			Id: "doviculus_chariot",
			Title: "Doviculus's Chariot",
			ModelPath: "vehicles/d25_avatarcar/rig/d25_avatarcar",
			WheelBones: FourWheels, SteerWheels: FourSteer, DriveWheels: FourDriveAwd,
			SteeringWheelBone: null,
			Mass: 1550f, MaxSpeed: 980f, BoostSpeed: 1460f, EngineForce: 880f,
			MaxSteerAngle: 33f, WheelRadius: 21f, SuspensionRest: 15f,
			SeatOffset: new Vector3( 2.8f, 0f, 15.8f ),
			HandTargetOffset: new Vector3( 24f, 0f, 46f ), HandHalfWidth: 11f,
			FootTargetOffset: new Vector3( 18f, 0f, 10f ), FootHalfWidth: 7f,
			DriverTilt: 10f,
			EngineBank: "D25_Chariot", EngineLoopPrefix: "D25_DAvatar_EngineLoop_Idle",
			BoostBank: "D25_Chariot", BoostLoopPrefix: "D25_DAvatar_Boost_Loop",
			StartBank: "FactionD_Vehicles_RSX", StartPrefix: "D25_DAvatar_Engine_Start",
			StopBank: "FactionD_Vehicles_RSX", StopPrefix: "D25_DAvatar_Engine_Off"
		),
		new(
			Id: "tainted_coil_bike",
			Title: "Tainted Coil Bike",
			ModelPath: "vehicles/d28_fast/rig/d28_fast",
			WheelBones: BikeWheels, SteerWheels: BikeSteer, DriveWheels: BikeDrive,
			SteeringWheelBone: null, HandlebarBone: "Handlebars",
			Mass: 680f, MaxSpeed: 1060f, BoostSpeed: 1560f, EngineForce: 960f,
			MaxSteerAngle: 36f, WheelRadius: 17f, SuspensionRest: 10f,
			SuspensionStiffness: 195f, SuspensionDamping: 25f, LateralGrip: 11f,
			IsTwoWheeler: true,
			SeatOffset: new Vector3( 2.2f, -1.1f, -4f ),
			HandTargetOffset: new Vector3( 28f, 0f, 36f ), HandHalfWidth: 11f,
			FootTargetOffset: new Vector3( 18f, 0f, 14f ), FootHalfWidth: 13f,
			DriverTilt: 18f,
			EngineBank: "D28_Fast", EngineLoopPrefix: "D28_Fast_engine_idle",
			BoostBank: "D28_Fast", BoostLoopPrefix: "D28_Fast_engine_accelerate",
			StartBank: "FactionD_Vehicles_RSX", StartPrefix: "D28_Fast_engine_start",
			StopBank: "FactionD_Vehicles_RSX", StopPrefix: "D28_Fast_engine_off"
		),
	];

	[SkipHotload]
	static readonly Dictionary<string, BrutalVehicleDefinition> ById = All.ToDictionary( x => x.Id, StringComparer.OrdinalIgnoreCase );

	public static BrutalVehicleDefinition Find( string id ) =>
		!string.IsNullOrEmpty( id ) && ById.TryGetValue( id, out var def ) ? def : null;
}
