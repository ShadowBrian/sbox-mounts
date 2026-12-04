namespace BuddhaEngine.CostumeQuest;

/// <summary>
/// Mounting implementation for Costume Quest (Steam app 115100).
/// </summary>
public sealed class Mount : BuddhaGameMount
{
	public override string Ident => "costume_quest";
	public override string Title => "Costume Quest";
	public override long AppId => 115100;
}
