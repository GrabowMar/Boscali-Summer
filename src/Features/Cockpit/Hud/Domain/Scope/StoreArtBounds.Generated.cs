namespace BoscaliSummer.Features.Hud.Domain.Scope
{
    internal static partial class StoreArtBounds
    {
        public static bool TryGet(string sprite, out ArtBounds bounds)
        {
            switch (sprite)
            {
                case "UGV1_SAM_cargoIcon": bounds = new ArtBounds(0.2832f, 0.2148f, 0.7070f, 0.7422f); return true;
                case "UGV1_grenade_cargoIcon": bounds = new ArtBounds(0.2832f, 0.2578f, 0.7070f, 0.7422f); return true;
                case "UGVDozer1_cargoIcon": bounds = new ArtBounds(0.2012f, 0.2305f, 0.8359f, 0.7188f); return true;
                case "icon_bomb_cluster1": bounds = new ArtBounds(0.2109f, 0.3516f, 0.8262f, 0.6484f); return true;
                case "weaponIcon_20mm_rotary_turret": bounds = new ArtBounds(0.1309f, 0.2227f, 0.9121f, 0.7422f); return true;
                case "weaponIcon_27mm": bounds = new ArtBounds(0.0117f, 0.4062f, 0.9863f, 0.6250f); return true;
                case "weaponIcon_30mm_rotary": bounds = new ArtBounds(0.0430f, 0.4141f, 0.9492f, 0.6328f); return true;
                case "weaponIcon_40mmGrenade": bounds = new ArtBounds(0.0547f, 0.1992f, 0.9336f, 0.6758f); return true;
                case "weaponIcon_50cal": bounds = new ArtBounds(0.0020f, 0.3633f, 0.9980f, 0.6445f); return true;
                case "weaponIcon_57mm": bounds = new ArtBounds(0.0156f, 0.2383f, 0.9688f, 0.6914f); return true;
                case "weaponIcon_57mm_pod": bounds = new ArtBounds(0.0332f, 0.4258f, 0.9590f, 0.6289f); return true;
                case "weaponIcon_6x6_1_AA": bounds = new ArtBounds(0.1328f, 0.0547f, 0.8457f, 0.7969f); return true;
                case "weaponIcon_6x6_1_APC": bounds = new ArtBounds(0.1328f, 0.0977f, 0.8457f, 0.7969f); return true;
                case "weaponIcon_6x6_1_AT": bounds = new ArtBounds(0.1328f, 0.1211f, 0.8457f, 0.7969f); return true;
                case "weaponIcon_6x6_1_IFV": bounds = new ArtBounds(0.1328f, 0.1484f, 0.8457f, 0.7969f); return true;
                case "weaponIcon_76mm": bounds = new ArtBounds(0.0156f, 0.2383f, 0.9688f, 0.6914f); return true;
                case "weaponIcon_AAM1": bounds = new ArtBounds(0.1191f, 0.3633f, 0.8848f, 0.6367f); return true;
                case "weaponIcon_AAM2": bounds = new ArtBounds(0.0293f, 0.4102f, 0.9629f, 0.5859f); return true;
                case "weaponIcon_AAM3": bounds = new ArtBounds(0.0469f, 0.4141f, 0.9531f, 0.5859f); return true;
                case "weaponIcon_AAM4": bounds = new ArtBounds(0.0254f, 0.3711f, 0.9648f, 0.6289f); return true;
                case "weaponIcon_AGM1": bounds = new ArtBounds(0.1152f, 0.3477f, 0.8672f, 0.6445f); return true;
                case "weaponIcon_AGM1_scanner": bounds = new ArtBounds(0.1445f, 0.3242f, 0.8633f, 0.6211f); return true;
                case "weaponIcon_AGM2": bounds = new ArtBounds(0.0879f, 0.2852f, 0.9297f, 0.7188f); return true;
                case "weaponIcon_AIR-2_Genie": bounds = new ArtBounds(0.0391f, 0.2773f, 0.9590f, 0.7227f); return true;
                case "weaponIcon_ARH1": bounds = new ArtBounds(0.1016f, 0.3984f, 0.9004f, 0.6094f); return true;
                case "weaponIcon_ARM1": bounds = new ArtBounds(0.0098f, 0.3828f, 0.9824f, 0.6172f); return true;
                case "weaponIcon_AShM1": bounds = new ArtBounds(0.1055f, 0.2930f, 0.9004f, 0.7031f); return true;
                case "weaponIcon_AShM2": bounds = new ArtBounds(0.0664f, 0.3516f, 0.9121f, 0.6602f); return true;
                case "weaponIcon_AShM3": bounds = new ArtBounds(0.0352f, 0.3555f, 0.9648f, 0.6445f); return true;
                case "weaponIcon_ATGM1": bounds = new ArtBounds(0.1934f, 0.3359f, 0.7988f, 0.6719f); return true;
                case "weaponIcon_HLT-R": bounds = new ArtBounds(0.2148f, 0.1719f, 0.8711f, 0.6797f); return true;
                case "weaponIcon_IRMS1": bounds = new ArtBounds(0.1973f, 0.4414f, 0.8320f, 0.5547f); return true;
                case "weaponIcon_LightTruck1": bounds = new ArtBounds(0.1602f, 0.0000f, 0.8730f, 0.8203f); return true;
                case "weaponIcon_agm_heavy": bounds = new ArtBounds(0.0371f, 0.2930f, 0.9688f, 0.6680f); return true;
                case "weaponIcon_arm2": bounds = new ArtBounds(0.1426f, 0.3984f, 0.8828f, 0.6016f); return true;
                case "weaponIcon_ballisticMissile1": bounds = new ArtBounds(0.0566f, 0.3398f, 0.8945f, 0.6641f); return true;
                case "weaponIcon_ballisticMissile1_nuclear": bounds = new ArtBounds(0.0566f, 0.3398f, 0.8945f, 0.6641f); return true;
                case "weaponIcon_bomb_125": bounds = new ArtBounds(0.2207f, 0.4180f, 0.7793f, 0.5703f); return true;
                case "weaponIcon_bomb_250": bounds = new ArtBounds(0.1562f, 0.3984f, 0.8535f, 0.5938f); return true;
                case "weaponIcon_bomb_250_glide": bounds = new ArtBounds(0.1348f, 0.3555f, 0.8594f, 0.5859f); return true;
                case "weaponIcon_bomb_500": bounds = new ArtBounds(0.0957f, 0.2500f, 0.9062f, 0.7500f); return true;
                case "weaponIcon_bomb_500_glide": bounds = new ArtBounds(0.0957f, 0.3867f, 0.9160f, 0.6055f); return true;
                case "weaponIcon_bomb_glide1": bounds = new ArtBounds(0.1504f, 0.3594f, 0.8477f, 0.6406f); return true;
                case "weaponIcon_bomb_penetrator1": bounds = new ArtBounds(0.0371f, 0.2461f, 0.9629f, 0.7539f); return true;
                case "weaponIcon_bomb_ufo": bounds = new ArtBounds(0.0957f, 0.2305f, 0.9395f, 0.7930f); return true;
                case "weaponIcon_cargoHook": bounds = new ArtBounds(0.2832f, 0.1484f, 0.7051f, 0.8242f); return true;
                case "weaponIcon_cruiseMissile": bounds = new ArtBounds(0.0410f, 0.3828f, 0.9590f, 0.6445f); return true;
                case "weaponIcon_cruiseMissileNuclear": bounds = new ArtBounds(0.1816f, 0.1211f, 0.8184f, 0.6797f); return true;
                case "weaponIcon_demolition": bounds = new ArtBounds(0.0039f, 0.3555f, 0.9941f, 0.6484f); return true;
                case "weaponIcon_fuelContainer_10000": bounds = new ArtBounds(0.1973f, 0.2344f, 0.8066f, 0.7617f); return true;
                case "weaponIcon_gatlingGun": bounds = new ArtBounds(0.0098f, 0.3281f, 0.9844f, 0.6445f); return true;
                case "weaponIcon_gunPod_20mm": bounds = new ArtBounds(0.0723f, 0.3945f, 0.9277f, 0.6523f); return true;
                case "weaponIcon_guns_ufo": bounds = new ArtBounds(0.1250f, 0.2305f, 0.9395f, 0.7930f); return true;
                case "weaponIcon_jammingPod1": bounds = new ArtBounds(0.1230f, 0.3320f, 0.9473f, 0.6289f); return true;
                case "weaponIcon_laser1": bounds = new ArtBounds(0.1348f, 0.2344f, 0.8965f, 0.6289f); return true;
                case "weaponIcon_missile_ufo": bounds = new ArtBounds(0.0625f, 0.2070f, 0.9395f, 0.7930f); return true;
                case "weaponIcon_munitionsContainer": bounds = new ArtBounds(0.1660f, 0.2109f, 0.8281f, 0.7891f); return true;
                case "weaponIcon_munitionsPallet1": bounds = new ArtBounds(0.1855f, 0.2656f, 0.8223f, 0.6992f); return true;
                case "weaponIcon_munitionsPallet2": bounds = new ArtBounds(0.3496f, 0.2656f, 0.6484f, 0.6992f); return true;
                case "weaponIcon_nuclearBomb1": bounds = new ArtBounds(0.0098f, 0.4141f, 0.9785f, 0.6211f); return true;
                case "weaponIcon_radarContainer1": bounds = new ArtBounds(0.2285f, 0.1484f, 0.7686f, 0.7871f); return true;
                case "weaponIcon_rocket1": bounds = new ArtBounds(0.0840f, 0.4414f, 0.9453f, 0.5820f); return true;
                case "weaponIcon_rocket2": bounds = new ArtBounds(0.0684f, 0.3672f, 0.8906f, 0.6289f); return true;
                case "weaponIcon_shield_ufo": bounds = new ArtBounds(0.0625f, 0.0000f, 0.9395f, 0.9688f); return true;
                case "weaponIcon_troops1": bounds = new ArtBounds(0.2988f, 0.1953f, 0.7070f, 0.7148f); return true;
                case "weaponicon_flares": bounds = new ArtBounds(0.0086f, 0.0115f, 0.9914f, 0.9885f); return true;
                case "weaponicon_radarJammer": bounds = new ArtBounds(0.1797f, 0.2344f, 0.8516f, 0.8203f); return true;
                default: bounds = default; return false;
            }
        }
    }
}
