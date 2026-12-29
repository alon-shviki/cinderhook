namespace Cinderhook.Client.Game;

// All numbers, in pixels and seconds. See Notes/Design/Core Loop.
static class Tuning
{
    // Player and movement
    public const float PlayerW = 20, PlayerH = 32;
    public const float RunSpeed = 240, GroundAccel = 2400, GroundDecel = 3000, AirAccel = 1400, AirDecel = 200;
    public const float GravityUp = 1600, GravityDown = 2100, MaxFall = 900, MaxSpeed = 900;
    public const float JumpVel = -600, JumpCutBelow = -200, JumpCut = 0.5f, CoyoteTime = 0.10f, BufferTime = 0.12f;
    public const float WallBounce = 0.3f;

    // Grapple
    public const float HookRange = 300, AimCone = 35, AimSnap = 16, KeyAimSide = 150, KeyAimUp = 220, KeyRingAbove = 20;
    public const float AutoReel = 220, ReelUp = 450, PayOut = 250, RopeMin = 40, RopeMax = 300;
    public const float Pump = 900, SettleDamping = 4;
    public const float RopeJumpAdd = -300, RopeJumpMin = -480, RopeJumpBoost = 1.1f;

    // Gun
    public const int MaxAmmo = 6;
    public const float FireDelay = 0.16f, BulletSpeed = 900, BulletLife = 0.45f, ReloadTime = 1;
    public const float AutoAimRange = 360, DownShotAim = 0.5f, DownShotLift = 90, BulletRadius = 4;

    // Kick
    public const float KickActive = 0.18f, KickCooldown = 0.35f, KickW = 36, KickH = 30;
    public const float KickBoost = 260, DiveSpeed = 700, KickKnockback = 400, KickBounce = -520;
    public const float KickFastSpeed = 450, KickSafeTime = 0.3f;
    public const int KickDamage = 2, KickFastDamage = 4;

    // Hit-stop, health
    public const float StopKickHit = 0.07f, StopKill = 0.05f, StopHurt = 0.12f;
    public const int MaxHearts = 4;
    public const float InvulnTime = 1.2f, HurtVx = 250, HurtVy = -300, FlashTime = 0.12f;

    // Enemies
    public const float CrawlerW = 24, CrawlerH = 18, PatrolSpeed = 50, ChargeSpeed = 150;
    public const float CrawlerSight = 140, CrawlerWindup = 0.35f, ChargeTime = 0.8f, CrawlerRecover = 0.5f;
    public const float WispSize = 22, WispDrift = 70, WispBob = 18, WispSight = 260, WispStrike = 120;
    public const float WispWindup = 0.5f, DashSpeed = 380, DashTime = 0.35f, WispRecover = 0.8f;
    public const float StaggerTime = 0.35f, KnockbackDrag = 8, FreezeDistance = 600;
    public const int CrawlerHp = 2, WispHp = 1;
    public const int Crawlers = 2, MaxCrawlers = 8, Wisps = 1, MaxWisps = 6, SafeLedges = 2, FirstFloorSafeLedges = 4;
    public const float DropClearance = 50, FirstFloorExtraWindup = 0.3f, FirstFloorDashSpeed = 260;

    // Lava
    public const float LavaStart = 320, LavaWait = 4, LavaSpeed = 28, LavaSpeedPerFloor = 8, LavaMaxSpeed = 90;
    public const float LavaFarDistance = 650, LavaCatchUp = 3, LavaLaunch = -1100, LavaPause = 1.5f;
    public const float LandingLavaGap = 500, CullBelowLava = 400;

    // Level
    public const int LedgesPerFloor = 10;
    public const float MinRise = 80, MaxRise = 170, MinLedgeW = 100, MaxLedgeW = 180;
    public const float AnchorAbove = 90, AnchorReach = 270, AnchorInset = 20, RingMinX = 40, RingMaxX = 500;
    public const float BonusRingChance = 0.3f;

    // Score
    public const float PixelsPerPoint = 10;
    public const int KillPoints = 100, MaxCombo = 8, FloorPoints = 500;
}
