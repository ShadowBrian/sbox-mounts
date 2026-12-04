using System;

namespace BuddhaEngine.BrutalLegend;

public enum BrutalFaction
{
	Ironheade,
	DrowningDoom,
	TaintedCoil,
	Wildlife
}

public static class BrutalFactions
{
	public const string Ironheade = "brutal_ironheade";
	public const string DrowningDoom = "brutal_drowning_doom";
	public const string TaintedCoil = "brutal_tainted_coil";
	public const string Wildlife = "brutal_wildlife";

	public static string ToFactionId( BrutalFaction faction ) => faction switch
	{
		BrutalFaction.Ironheade => Ironheade,
		BrutalFaction.DrowningDoom => DrowningDoom,
		BrutalFaction.TaintedCoil => TaintedCoil,
		BrutalFaction.Wildlife => Wildlife,
		_ => Wildlife
	};
}

public sealed record BrutalNpcAttachment(
	string ModelPath,
	string BoneName,
	float Scale = 1f,
	bool BoneMerge = false,
	bool UseBindPoseOffset = false
);

public sealed record BrutalNpcSounds(
	string[] Speakers = null,
	string SwingBank = null,
	string[] SwingPrefixes = null,
	string ImpactBank = null,
	string[] ImpactPrefixes = null,
	string HurtBank = null,
	string[] HurtPrefixes = null,
	string DeathBank = null,
	string[] DeathPrefixes = null
);

public sealed record BrutalNpcDefinition(
	string Id,
	string Title,
	BrutalFaction Faction,
	string ModelPath,
	float MaxHealth = 120f,
	float WalkSpeed = 110f,
	float RunSpeed = 230f,
	float AttackDamage = 18f,
	float AttackRange = 78f,
	float AttackCooldown = 1.15f,
	float HitDelayFraction = 0.42f,
	float CapsuleRadius = 16f,
	float CapsuleHeight = 68f,
	float EyeHeight = 58f,
	string PreviewSequence = "action_breathe",
	string IdleAnim = null,
	string WalkAnim = null,
	string RunAnim = null,
	string[] AttackAnims = null,
	string[] FlinchAnims = null,
	string DeathAnim = null,
	BrutalNpcAttachment[] Attachments = null,
	BrutalNpcSounds Sounds = null
);

/// <summary>
/// Curated roster of spawnable Brütal Legend NPCs across all four factions
/// (Ironheade, Drowning Doom, Tainted Coil, and Wildlife).
/// </summary>
public static class BrutalNpcCatalog
{
	public static readonly BrutalNpcDefinition[] All =
	[
		// ---- Ironheade (Friendly to Player / Allies, Hostile to Doom, Coil, Wildlife) ----
		new(
			Id: "ironheade_eddie_riggs",
			Title: "Eddie Riggs",
			Faction: BrutalFaction.Ironheade,
			ModelPath: "characters/bipeds/a01_avatar/rig/a01_avatar",
			MaxHealth: 260f, WalkSpeed: 120f, RunSpeed: 260f,
			AttackDamage: 28f, AttackRange: 84f, AttackCooldown: 0.95f,
			AttackAnims: ["action_melee_combo_a_1", "action_melee_combo_a_2", "action_melee_back_a"],
			Attachments:
			[
				new( "characters/bipeds/a01_avatar/model/a01_avatar_axe", "Rt_Prop" ),
				new( "characters/bipeds/a01_avatar/model/a01_avatar_guitar", "GuitarAttach", 0.8f )
			],
			Sounds: new(
				Speakers: ["ROAD"],
				SwingBank: "FactionA_A01_Avatar", SwingPrefixes: ["A01_Avatar_Axe_SwingC_", "A01_Avatar_Axe_FieryShort_"],
				ImpactBank: "FactionA_A01_Avatar", ImpactPrefixes: ["A01_Avatar_Melee_Impact_"]
			)
		),
		new(
			Id: "ironheade_headbanger",
			Title: "Headbanger",
			Faction: BrutalFaction.Ironheade,
			ModelPath: "characters/bipeds/a02_headbanger/rig/a02_headbanger",
			MaxHealth: 130f, WalkSpeed: 110f, RunSpeed: 235f,
			AttackDamage: 18f, AttackRange: 76f, AttackCooldown: 1.05f,
			AttackAnims: ["action_attack_focused_b", "action_attack_focused_c"],
			Sounds: new(
				Speakers: ["HED1", "HED2", "HED3", "HED4"],
				SwingBank: "FactionA_A02_HeadBanger", SwingPrefixes: ["A02_Headbanger_Block_"]
			)
		),
		new(
			Id: "ironheade_razor_girl",
			Title: "Razor Girl",
			Faction: BrutalFaction.Ironheade,
			ModelPath: "characters/bipeds/a03_crossbowgirl/rig/a03_crossbowgirl",
			MaxHealth: 100f, WalkSpeed: 115f, RunSpeed: 245f,
			AttackDamage: 16f, AttackRange: 76f, AttackCooldown: 1.05f,
			AttackAnims: ["action_attack_melee", "action_attack_range"],
			Attachments:
			[
				new( "characters/bipeds/a03_crossbowgirl/rig/accessories/a_shirt", null, BoneMerge: true ),
				new( "characters/bipeds/a03_crossbowgirl/model/accessories/a_hair", "Head", UseBindPoseOffset: true ),
				new( "characters/bipeds/a03_crossbowgirl/model/a03_crossbowgirl_xbow", "XBow1" )
			],
			Sounds: new(
				Speakers: ["RUN1", "RUN2", "RUN3", "RUN4"],
				SwingBank: "FactionA_A03_CrossbowGirl", SwingPrefixes: ["A03_Crossbowgirl_Rocket_Launc", "A03_Crossbowgirl_Backfire_"],
				ImpactBank: "FactionA_A03_CrossbowGirl", ImpactPrefixes: ["A03_Crossbowgirl_BoltImpact_"]
			)
		),
		new(
			Id: "ironheade_thunderhog",
			Title: "Thunderhog Sapper",
			Faction: BrutalFaction.Ironheade,
			ModelPath: "characters/bipeds/a04_sapper/rig/a04_sapper",
			MaxHealth: 140f, WalkSpeed: 105f, RunSpeed: 225f,
			AttackDamage: 20f, AttackRange: 78f, AttackCooldown: 1.15f,
			AttackAnims: ["action_attack_melee", "action_attack"],
			Attachments: [new( "characters/bipeds/a04_sapper/model/a04_amps", "BackProp" )],
			Sounds: new(
				Speakers: ["SAP1", "SAP2", "SAP3"],
				SwingBank: "FactionA_A04_Sapper", SwingPrefixes: ["A04_Sapper_AttackAOE_"]
			)
		),
		new(
			Id: "ironheade_bouncer",
			Title: "Bouncer",
			Faction: BrutalFaction.Ironheade,
			ModelPath: "characters/bipeds/a05_fist/rig/a05_fist",
			MaxHealth: 240f, WalkSpeed: 95f, RunSpeed: 205f,
			AttackDamage: 32f, AttackRange: 88f, AttackCooldown: 1.35f,
			CapsuleRadius: 20f, CapsuleHeight: 78f, EyeHeight: 68f,
			AttackAnims: ["action_attack_focused", "action_attack_overheadsmash"],
			Sounds: new(
				Speakers: ["BCR1", "BCR2", "BCR3", "BCR4"],
				SwingBank: "FactionA_A05_Fist", SwingPrefixes: ["A05_Fist_Punch_", "A05_Fist_IdlePunch_"]
			)
		),
		new(
			Id: "ironheade_lita",
			Title: "Lita Halford",
			Faction: BrutalFaction.Ironheade,
			ModelPath: "characters/bipeds/a20_lita/rig/a20_lita",
			MaxHealth: 210f, WalkSpeed: 120f, RunSpeed: 255f,
			AttackDamage: 24f, AttackRange: 82f, AttackCooldown: 1.0f,
			AttackAnims: ["action_attack_a", "action_attack_b", "action_attack_melee"],
			Attachments: [new( "characters/bipeds/a20_lita/rig/a20_halberd", "Rt_Prop" )],
			Sounds: new(
				Speakers: ["LITA"],
				SwingBank: "FactionA_Units_RSX", SwingPrefixes: ["lars_sword_swing_"]
			)
		),
		new(
			Id: "ironheade_lars",
			Title: "Lars Halford",
			Faction: BrutalFaction.Ironheade,
			ModelPath: "characters/bipeds/a21_lars/rig/a21_lars",
			MaxHealth: 230f, WalkSpeed: 115f, RunSpeed: 245f,
			AttackDamage: 26f, AttackRange: 82f, AttackCooldown: 1.05f,
			AttackAnims: ["action_attack_a", "action_attack_b", "action_attack_c"],
			Attachments: [new( "characters/bipeds/a21_lars/model/a21_sword", "Rt_Prop" )],
			Sounds: new(
				Speakers: ["LARS"],
				SwingBank: "FactionA_Units_RSX", SwingPrefixes: ["lars_sword_swing_"]
			)
		),
		new(
			Id: "ironheade_ophelia",
			Title: "Ophelia (Ironheade)",
			Faction: BrutalFaction.Ironheade,
			ModelPath: "characters/bipeds/b01_girl/rig/b01_girl",
			MaxHealth: 220f, WalkSpeed: 120f, RunSpeed: 255f,
			AttackDamage: 24f, AttackRange: 82f, AttackCooldown: 1.0f,
			AttackAnims: ["action_attack_a", "action_attack_b", "action_attack_d", "action_attack_e"],
			Attachments: [new( "characters/bipeds/b01_girlrobes/model/b01_sword", "Rt_Prop" )],
			Sounds: new(
				Speakers: ["OPHE"],
				SwingBank: "FactionB_B01_Avatar", SwingPrefixes: ["B01_Swings"]
			)
		),
		new(
			Id: "ironheade_ozzy_guardian",
			Title: "Guardian of Metal (Ozzy)",
			Faction: BrutalFaction.Ironheade,
			ModelPath: "characters/bipeds/n23_ozzyguardian/rig/n23_ozzyguardian",
			MaxHealth: 400f, WalkSpeed: 95f, RunSpeed: 150f,
			AttackDamage: 25f, AttackRange: 86f, AttackCooldown: 1.2f,
			CapsuleRadius: 20f, CapsuleHeight: 78f, EyeHeight: 68f,
			PreviewSequence: "relaxed_breathe",
			IdleAnim: "relaxed_breathe", WalkAnim: "relaxed_walk", RunAnim: "relaxed_walk",
			AttackAnims: ["relaxed_talk"],
			Sounds: new(
				Speakers: ["GRDN", "OZZY"],
				SwingBank: "FactionA_A01_Avatar", SwingPrefixes: ["A01_Avatar_Axe_FieryShort_"]
			)
		),
		new(
			Id: "ironheade_kill_master",
			Title: "Kill Master (Lemmy)",
			Faction: BrutalFaction.Ironheade,
			ModelPath: "characters/bipeds/a23_killmaster/rig/a23_killmaster",
			MaxHealth: 260f, WalkSpeed: 110f, RunSpeed: 230f,
			AttackDamage: 24f, AttackRange: 82f, AttackCooldown: 1.1f,
			Sounds: new(
				Speakers: ["KMSR"],
				SwingBank: "FactionA_Units_RSX", SwingPrefixes: ["lars_sword_swing_"]
			)
		),
		new(
			Id: "ironheade_fire_baron",
			Title: "Fire Baron (Rob Halford)",
			Faction: BrutalFaction.Ironheade,
			ModelPath: "characters/bipeds/a24_halfordbaron/rig/a24_halfordbaron",
			MaxHealth: 260f, WalkSpeed: 115f, RunSpeed: 245f,
			AttackDamage: 26f, AttackRange: 82f, AttackCooldown: 1.05f,
			Sounds: new(
				Speakers: ["BRON"],
				SwingBank: "FactionA_A01_Avatar", SwingPrefixes: ["A01_Avatar_Axe_FieryShort_"]
			)
		),
		new(
			Id: "ironheade_mangus",
			Title: "Mangus",
			Faction: BrutalFaction.Ironheade,
			ModelPath: "characters/bipeds/a10_tophat/rig/a10_tophat",
			MaxHealth: 220f, WalkSpeed: 110f, RunSpeed: 235f,
			AttackDamage: 22f, AttackRange: 82f, AttackCooldown: 1.1f,
			Sounds: new(
				Speakers: ["MNGS"],
				SwingBank: "FactionA_Units_RSX", SwingPrefixes: ["lars_sword_swing_"]
			)
		),

		// ---- Drowning Doom (Hostile to Player, Ironheade, Tainted Coil, Wildlife) ----
		new(
			Id: "doom_ophelia",
			Title: "Ophelia (Drowning Doom)",
			Faction: BrutalFaction.DrowningDoom,
			ModelPath: "characters/bipeds/b01_avatar/rig/b01_avatar",
			MaxHealth: 260f, WalkSpeed: 120f, RunSpeed: 260f,
			AttackDamage: 26f, AttackRange: 84f, AttackCooldown: 0.95f,
			AttackAnims: ["action_melee_combo_a_1", "action_melee_combo_a_2", "action_melee_back_a"],
			Attachments: [new( "characters/bipeds/b01_girlrobes/model/b01_sword", "Rt_Prop" )],
			Sounds: new(
				Speakers: ["OPHE"],
				SwingBank: "FactionB_B01_Avatar", SwingPrefixes: ["B01_Swings"],
				DeathBank: "FactionB_Units_RSX", DeathPrefixes: ["B01_DeathFall"]
			)
		),
		new(
			Id: "doom_gravedigger",
			Title: "Gravedigger",
			Faction: BrutalFaction.DrowningDoom,
			ModelPath: "characters/bipeds/b02_gravedigger/rig/b02_gravedigger",
			MaxHealth: 115f, WalkSpeed: 105f, RunSpeed: 225f,
			AttackDamage: 18f, AttackRange: 78f, AttackCooldown: 1.1f,
			AttackAnims: ["action_attack_focused"],
			Attachments: [new( "characters/bipeds/b02_gravedigger/model/b02_gravedigger_shovel", "Lf_Prop" )],
			Sounds: new(
				Speakers: ["GDG1", "GDG2", "GDG3", "GDG4"],
				SwingBank: "FactionB_B02_GraveDigger", SwingPrefixes: ["B02_GraveDigger_Swing"],
				ImpactBank: "FactionB_B02_GraveDigger", ImpactPrefixes: ["B02_GraveDigger_Impact"]
			)
		),
		new(
			Id: "doom_frightwig",
			Title: "Frightwig",
			Faction: BrutalFaction.DrowningDoom,
			ModelPath: "characters/others/b18_hairhead/rig/b18_hairhead",
			MaxHealth: 150f, WalkSpeed: 110f, RunSpeed: 230f,
			AttackDamage: 20f, AttackRange: 86f, AttackCooldown: 1.15f,
			WalkAnim: "action_walk_forward",
			AttackAnims: ["action_attack_ranged"],
			Sounds: new(
				Speakers: ["HAR1", "HAR2", "HAR3", "HAR4"],
				SwingBank: "FactionB_B18_Hairhead", SwingPrefixes: ["B18_Hairhead_Attack"]
			)
		),
		new(
			Id: "doom_reaper",
			Title: "The Reaper",
			Faction: BrutalFaction.DrowningDoom,
			ModelPath: "characters/bipeds/b20_reaper/rig/b20_reaper",
			MaxHealth: 280f, WalkSpeed: 110f, RunSpeed: 245f,
			AttackDamage: 30f, AttackRange: 92f, AttackCooldown: 1.1f,
			CapsuleRadius: 20f, CapsuleHeight: 82f, EyeHeight: 72f,
			Sounds: new(
				SwingBank: "FactionB_B20_Reaper", SwingPrefixes: ["B20_Reaper_Swing", "B20_Reaper_SoulSuck"],
				ImpactBank: "FactionB_B20_Reaper", ImpactPrefixes: ["B20_Reaper_SoulImpact"]
			)
		),

		// ---- Tainted Coil (Hostile to Player, Ironheade, Drowning Doom, Wildlife) ----
		new(
			Id: "coil_doviculus",
			Title: "Emperor Doviculus",
			Faction: BrutalFaction.TaintedCoil,
			ModelPath: "characters/bipeds/d01_avatar/rig/d01_avatar",
			MaxHealth: 360f, WalkSpeed: 115f, RunSpeed: 255f,
			AttackDamage: 34f, AttackRange: 96f, AttackCooldown: 1.0f,
			CapsuleRadius: 20f, CapsuleHeight: 84f, EyeHeight: 74f,
			AttackAnims: ["action_melee_combo_a_1", "action_melee_combo_a_2", "action_melee_combo_a_3"],
			Attachments: [new( "characters/bipeds/d01_avatar/model/d01_avatar_staff", "Rt_Prop" )],
			Sounds: new(
				Speakers: ["DOVC"],
				SwingBank: "D01_Avatar", SwingPrefixes: ["D01_Avatar_melee_"]
			)
		),
		new(
			Id: "coil_battle_nun",
			Title: "Battle Nun",
			Faction: BrutalFaction.TaintedCoil,
			ModelPath: "characters/bipeds/d11_nun/rig/d11_nun",
			MaxHealth: 150f, WalkSpeed: 115f, RunSpeed: 245f,
			AttackDamage: 22f, AttackRange: 82f, AttackCooldown: 1.05f,
			AttackAnims: ["action_attack_melee", "action_attack_focused", "action_attack_area"],
			Sounds: new(
				Speakers: ["NUN1", "NUN2", "NUN3", "NUN4"],
				SwingBank: "D11_Nun", SwingPrefixes: ["D11_Nun_Melee_Swing", "D11_Nun_Scream_Start"],
				HurtBank: "D00_VO", HurtPrefixes: ["VO_Nun_Damage_"]
			)
		),
		new(
			Id: "coil_soul_sucker",
			Title: "Soul Sucker",
			Faction: BrutalFaction.TaintedCoil,
			ModelPath: "characters/bipeds/d02_bladehead/rig/d02_bladehead",
			MaxHealth: 110f, WalkSpeed: 115f, RunSpeed: 240f,
			AttackDamage: 18f, AttackRange: 78f, AttackCooldown: 1.05f,
			AttackAnims: ["action_attack_focused"],
			Sounds: new(
				Speakers: ["BRE1"],
				SwingBank: "D02_Bladehead", SwingPrefixes: ["D02_Bladeahead_Attack_"]
			)
		),
		new(
			Id: "coil_punishing_party",
			Title: "Punishing Party",
			Faction: BrutalFaction.TaintedCoil,
			ModelPath: "characters/bipeds/d04_dominatrix/rig/d04_dominatrix",
			MaxHealth: 135f, WalkSpeed: 115f, RunSpeed: 240f,
			AttackDamage: 20f, AttackRange: 84f, AttackCooldown: 1.1f,
			WalkAnim: "action_walk_forward",
			AttackAnims: ["action_attack_melee"],
			Attachments: [new( "characters/bipeds/d04_dominatrix/model/d04_dominatrix_spear", "Rt_Prop" )],
			Sounds: new(
				Speakers: ["DMX1", "DMX2", "DMX3", "DMX4"],
				SwingBank: "D04_Knifegang", SwingPrefixes: ["D04_Knifegang_Girl_Throw"]
			)
		),
		new(
			Id: "coil_druid",
			Title: "Tainted Druid",
			Faction: BrutalFaction.TaintedCoil,
			ModelPath: "characters/bipeds/d06_druid/rig/d06_druid",
			MaxHealth: 185f, WalkSpeed: 105f, RunSpeed: 225f,
			AttackDamage: 24f, AttackRange: 86f, AttackCooldown: 1.15f,
			AttackAnims: ["action_attack_a", "action_attack_b", "action_attack_c", "action_attack_d"],
			Attachments: [new( "characters/bipeds/d06_druid/model/d06_sword", "Lf_Prop" )],
			Sounds: new(
				Speakers: ["DRU1", "DRU2", "DRU3"],
				SwingBank: "D06_Druid", SwingPrefixes: ["D06_Druid_SwordSwing"]
			)
		),
		new(
			Id: "coil_lionwhyte",
			Title: "General Lionwhyte",
			Faction: BrutalFaction.TaintedCoil,
			ModelPath: "characters/bipeds/l01_lionwhyte/rig/l01_lionwhyte",
			MaxHealth: 270f, WalkSpeed: 120f, RunSpeed: 260f,
			AttackDamage: 26f, AttackRange: 84f, AttackCooldown: 0.95f,
			AttackAnims: ["action_melee_combo_a1", "action_melee_combo_a2", "action_melee_combo_a3", "action_melee_combo_a4"],
			Attachments: [new( "characters/bipeds/l01_lionwhyte/rig/l01_lionwhyte_mic", "Rt_Prop" )],
			Sounds: new(
				Speakers: ["LION"],
				SwingBank: "FactionL_Units", SwingPrefixes: ["L01_Lionwhyte_hair_flaps_"]
			)
		),
		new(
			Id: "coil_pit_boss",
			Title: "Pit Boss",
			Faction: BrutalFaction.TaintedCoil,
			ModelPath: "characters/bipeds/l08_pitboss/rig/l08_pitboss",
			MaxHealth: 240f, WalkSpeed: 95f, RunSpeed: 205f,
			AttackDamage: 32f, AttackRange: 88f, AttackCooldown: 1.3f,
			CapsuleRadius: 20f, CapsuleHeight: 78f, EyeHeight: 68f,
			AttackAnims: ["action_attack_overheadsmash", "action_attack_translating"],
			Attachments: [new( "characters/bipeds/l08_pitboss/model/l08_headset", "Head" )],
			Sounds: new(
				Speakers: ["PBOS"],
				SwingBank: "Bosses_PitBoss", SwingPrefixes: ["Bosses_Pitboss_AttackSweetner", "Bosses_PitBoss_FistImpact_"],
				ImpactBank: "Bosses_PitBoss", ImpactPrefixes: ["Bosses_PitBoss_FistImpact_"]
			)
		),
		new(
			Id: "coil_warfather",
			Title: "Warfather",
			Faction: BrutalFaction.TaintedCoil,
			ModelPath: "characters/bipeds/d23_tall/rig/d23_tall",
			MaxHealth: 250f, WalkSpeed: 100f, RunSpeed: 215f,
			AttackDamage: 30f, AttackRange: 94f, AttackCooldown: 1.25f,
			CapsuleRadius: 20f, CapsuleHeight: 88f, EyeHeight: 76f,
			AttackAnims: ["action_attack"],
			Sounds: new(
				Speakers: ["WARF", "WRF2", "WRF3"],
				SwingBank: "D24_IronMaidenDemon", SwingPrefixes: ["D24_IronMaidenDemon_SwingAtta", "D24_IronMaidenDemon_Grunt"]
			)
		),
		new(
			Id: "coil_bleeding_death",
			Title: "Bleeding Death",
			Faction: BrutalFaction.TaintedCoil,
			ModelPath: "characters/bipeds/d24_demon/rig/d24_demon",
			MaxHealth: 380f, WalkSpeed: 105f, RunSpeed: 230f,
			AttackDamage: 40f, AttackRange: 108f, AttackCooldown: 1.3f,
			CapsuleRadius: 26f, CapsuleHeight: 100f, EyeHeight: 86f,
			AttackAnims: ["action_attack_focus", "action_jumpstomp"],
			Sounds: new(
				SwingBank: "D24_IronMaidenDemon", SwingPrefixes: ["D24_BleedingDeath_Swing", "D24_IronMaidenDemon_SwingAtta", "D24_IronMaidenDemon_Grunt"]
			)
		),

		// ---- Wildlife (Hostile to all non-Wildlife factions) ----
		new(
			Id: "wildlife_laser_panther",
			Title: "Laser Panther",
			Faction: BrutalFaction.Wildlife,
			ModelPath: "characters/quadrupeds/n20_lazerpanther/rig/n20_lazerpanther",
			MaxHealth: 150f, WalkSpeed: 130f, RunSpeed: 300f,
			AttackDamage: 24f, AttackRange: 88f, AttackCooldown: 0.95f,
			CapsuleRadius: 20f, CapsuleHeight: 46f, EyeHeight: 36f,
			WalkAnim: "action_walk", RunAnim: "action_run",
			AttackAnims: ["action_attack", "action_attack_swipe"],
			Sounds: new( SwingBank: "FactionN_RSX", SwingPrefixes: ["Beartrap_RoarAttack"] )
		),
		new(
			Id: "wildlife_tollusk",
			Title: "Tollusk",
			Faction: BrutalFaction.Wildlife,
			ModelPath: "characters/quadrupeds/n13_beartrapmouth/rig/n13_beartrapmouth",
			MaxHealth: 250f, WalkSpeed: 100f, RunSpeed: 220f,
			AttackDamage: 34f, AttackRange: 100f, AttackCooldown: 1.3f,
			CapsuleRadius: 26f, CapsuleHeight: 60f, EyeHeight: 48f,
			WalkAnim: "action_walk_forward", RunAnim: "action_run_forward",
			AttackAnims: ["action_attack_bite", "action_attack_swipe"],
			Sounds: new( SwingBank: "FactionN_RSX", SwingPrefixes: ["Beartrap_RoarAttack"] )
		),
		new(
			Id: "wildlife_razorfire_boar",
			Title: "Razorfire Boar",
			Faction: BrutalFaction.Wildlife,
			ModelPath: "characters/quadrupeds/n12_demondeer/rig/n12_demondeer",
			MaxHealth: 140f, WalkSpeed: 120f, RunSpeed: 280f,
			AttackDamage: 22f, AttackRange: 86f, AttackCooldown: 1.05f,
			CapsuleRadius: 20f, CapsuleHeight: 52f, EyeHeight: 42f,
			WalkAnim: "action_walk", RunAnim: "action_run",
			AttackAnims: ["action_attack"],
			Sounds: new( SwingBank: "FactionN_RSX", SwingPrefixes: ["DemonDeer_FieryCharge"] )
		),
		new(
			Id: "wildlife_metal_spider",
			Title: "Metal Spider",
			Faction: BrutalFaction.Wildlife,
			ModelPath: "characters/others/n03_mediumspider/rig/n03_mediumspider",
			MaxHealth: 100f, WalkSpeed: 120f, RunSpeed: 250f,
			AttackDamage: 16f, AttackRange: 80f, AttackCooldown: 1.0f,
			CapsuleRadius: 20f, CapsuleHeight: 42f, EyeHeight: 30f,
			AttackAnims: ["action_attack_melee_a", "action_attack_melee_b", "action_attack_melee_c", "action_attack_melee_d"],
			Sounds: new(
				SwingBank: "Bosses_SpiderQueen", SwingPrefixes: ["spiderqueen_melee_"],
				HurtBank: "Bosses_SpiderQueen", HurtPrefixes: ["spiderqueen_hit_"]
			)
		),
		new(
			Id: "wildlife_queen_spider",
			Title: "Metal Queen Spider",
			Faction: BrutalFaction.Wildlife,
			ModelPath: "characters/others/n04_largespider/rig/n04_largespider",
			MaxHealth: 320f, WalkSpeed: 105f, RunSpeed: 220f,
			AttackDamage: 34f, AttackRange: 112f, AttackCooldown: 1.25f,
			CapsuleRadius: 34f, CapsuleHeight: 68f, EyeHeight: 52f,
			AttackAnims: ["action_attack_melee", "action_attack_area", "action_attack_focused"],
			Sounds: new(
				SwingBank: "Bosses_SpiderQueen", SwingPrefixes: ["spiderqueen_melee_"],
				HurtBank: "Bosses_SpiderQueen", HurtPrefixes: ["spiderqueen_hit_"],
				DeathBank: "Bosses_SpiderQueen", DeathPrefixes: ["spiderqueen_collapse"]
			)
		),
		new(
			Id: "wildlife_hextadon",
			Title: "Hextadon",
			Faction: BrutalFaction.Wildlife,
			ModelPath: "characters/others/n14_metalmastodon/rig/n14_metalmastodon",
			MaxHealth: 420f, WalkSpeed: 95f, RunSpeed: 210f,
			AttackDamage: 44f, AttackRange: 120f, AttackCooldown: 1.4f,
			CapsuleRadius: 36f, CapsuleHeight: 86f, EyeHeight: 68f,
			PreviewSequence: "relaxed_breathe",
			IdleAnim: "relaxed_breathe", WalkAnim: "relaxed_walk_forward", RunAnim: "relaxed_run",
			AttackAnims: ["relaxed_attack"],
			DeathAnim: "relaxed_death",
			Sounds: new( SwingBank: "FactionN_RSX", SwingPrefixes: ["Beartrap_RoarAttack"] )
		),
	];

	static readonly Dictionary<string, BrutalNpcDefinition> ById = All.ToDictionary( x => x.Id, StringComparer.OrdinalIgnoreCase );

	public static BrutalNpcDefinition Find( string id ) =>
		!string.IsNullOrEmpty( id ) && ById.TryGetValue( id, out var def ) ? def : null;
}
