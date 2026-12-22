using System.Linq;

internal static class AmdProfilePolicies
{
    // Adapter defaults only. Do not touch the distinct UMD frame generation string.
    internal static readonly string[] Software = {
        "HKR,,dvr_ui_component_na,%REG_SZ%,false",
        "HKR,,cpumetrics_ui_component_NA,%REG_SZ%,false",
        "HKR,,AdvancedMetrics_NA,%REG_SZ%,false",
        "HKR,,InitDelay,%REG_DWORD%,0x0000000A",
        "HKR,,ShowRSOverlay,%REG_SZ%,true",
        "HKR,,HotkeysDisabled,%REG_DWORD%,0",
        "HKR,,ToggleRsHotkey,%REG_SZ%,\"Alt,R\"",
        "HKR,,AllowWebContent,%REG_SZ%,true",
        "HKR,,LogoUrl,%REG_SZ%,hide",
        "HKR,,SystemTray,%REG_SZ%,true",
        "HKR,,DrvFrameGenEnabled,%REG_DWORD%,1",
        "HKR,\"UMD\\DXVA\",ColorVibrance_ENABLE_DEF,%REG_SZ%,1",
    };

    internal static string[] ForProfile(int index)
    {
        return new[] { Go1, GoS, Go2 }[index].Concat(Software).ToArray();
    }

    private static readonly string[] Go1 = {
        "HKR,,DALNonStandardModesBCD5,%REG_BINARY%,07,20,12,80,00,00,00,00,08,00,12,80,00,00,00,00,09,00,16,00,00,00,00,00,10,00,16,00,00,00,00,00,10,80,19,20,00,00,00,00,12,00,19,20,00,00,00,00,14,40,25,60,00,00,00,00",
        "HKR,,DALRestrictedModesBCD5,%REG_BINARY%,16,00,12,00,00,00,00,00,12,80,10,24,00,00,00,00",
        "HKR,,DFPFreeSyncDefault,%REG_DWORD%,1",
        "HKR,,PP_WaitOnRegisterTimeout,%REG_DWORD%,0x2710",
        "HKR,,DALRULE_ALLOWMONITORRANGELIMITMODESCRT,%REG_DWORD%,0",
        "HKR,,LCDFreeSyncDefault,%REG_DWORD%,0x7",
        "HKR,,PP_UserVariBrightLevel,%REG_DWORD%,2",
        "HKR,,Dal_UserVariBrightLevel,%REG_DWORD%,2",
        "HKR,,DalFeatureEnablePsrSU,%REG_DWORD%,0",
        "HKR,,DalDisableZ10,%REG_DWORD%,1",
        "HKR,,EnableswGCFakeCGCG,%REG_DWORD%,1",
        "HKR,,DalEmbeddedIntegerScalingSupport,%REG_DWORD%,1",
        "HKR,,DalPSRFeatureEnable,%REG_DWORD%,0",
        "HKR,,DalWirelessDisplaySupport,%REG_DWORD%,1",
        "HKR,,DalDetectRequireHpdHigh,%REG_DWORD%,0",
        "HKR,,DisableFBCSupport,%REG_DWORD%,1",
        "HKR,,BDC7EDEA37E855EFFD36,%REG_BINARY%,59,79,07,9B",
        "HKR,,BDC7EDEA40E855EFFDFB,%REG_BINARY%,59,79,07,9B",
        "HKR,,DalMinBrightnessMillinits,%REG_DWORD%,0x1388",
    };
    private static readonly string[] GoS = {
        "HKR,,DALNonStandardModesBCD5,%REG_BINARY%,07,20,12,80,00,00,00,00,08,00,12,80,00,00,00,00,09,00,16,00,00,00,00,00,09,60,05,40,00,00,00,00,09,60,06,00,00,00,00,00,10,00,16,00,00,00,00,00,10,80,19,20,00,00,00,00,12,00,19,20,00,00,00,00,12,80,07,20,00,00,00,00,12,80,08,00,00,00,00,00,14,40,25,60,00,00,00,00,16,00,09,00,00,00,00,00,16,00,10,00,00,00,00,00,19,20,10,80,00,00,00,00",
        "HKR,,DalMinBrightnessMillinits,%REG_DWORD%,0x2710",
        "HKR,,DALRestrictedModesBCD5,%REG_BINARY%,08,00,06,00,00,00,00,00,10,24,07,68,00,00,00,00,12,80,10,24,00,00,00,00,16,00,12,00,00,00,00,00,16,80,10,50,00,00,00,00",
        "HKR,,DalEdgeDimmingLevelMapping,%REG_DWORD%,0x03000000",
        "HKR,,PP_WaitOnRegisterTimeout,%REG_DWORD%,0x2710",
        "HKR,\"UMD\\DXVA\",DynamicContrast_ENABLE_DEF,%REG_SZ%,0",
        "HKR,,DALRULE_ALLOWMONITORRANGELIMITMODESCRT,%REG_DWORD%,0",
        "HKR,\"UMD\\DXVA\",DXVA_WMV,%REG_SZ%,0",
        "HKR,\"UMD\\DXVA\",DXVA_WMV_DEF,%REG_SZ%,0",
        "HKR,,DXVA_WMV_NA,%REG_SZ%,1",
        "HKR,,DalSupportExternalPanelDrr,%REG_DWORD%,1",
        "HKR,,DalDisableZ10,%REG_DWORD%,1",
        "HKR,,EnableswGCForceAtcL24KbWa,%REG_DWORD%,1",
        "HKR,,DalPSRFeatureEnable,%REG_DWORD%,1",
        "HKR,,DisableFBCSupport,%REG_DWORD%,0",
        "HKR,,SmartDCSupported,%REG_DWORD%,1",
        "HKR,,SmartDCDefMode,%REG_DWORD%,0",
        "HKR,,DalDisplayableSupport,%REG_DWORD%,0",
        "HKR,,Gmx_EnableHwFlipQueue,%REG_DWORD%,0",
        "HKR,,KmdEnableHwFlipQueue,%REG_DWORD%,0",
        "HKR,,BDC72DEA40E855EFFDFB, %REG_BINARY%,59,79,07,9B",
        "HKR,,BDC7EDEA37E855EFFD36, %REG_BINARY%,59,79,07,9B",
        "HKR,,BDC7EDEA40E855EFFDFB, %REG_BINARY%,59,79,07,9B",
        "HKR,,BDC7F3EA40E855EFFDFB, %REG_BINARY%,59,79,07,9B",
        "HKR,,PP_UserVariBrightLevel,%REG_DWORD%,2",
        "HKR,,Dal_UserVariBrightLevel,%REG_DWORD%,2",
    };
    private static readonly string[] Go2 = {
        "HKR,,DALNonStandardModesBCD5,%REG_BINARY%,07,20,12,80,00,00,00,00,08,00,12,80,00,00,00,00,09,00,16,00,00,00,00,00,10,00,16,00,00,00,00,00,10,80,19,20,00,00,00,00,12,00,19,20,00,00,00,00,14,40,25,60,00,00,00,00",
        "HKR,,ProblemReportUrl,%REG_SZ%,show",
        "HKR,,DALRestrictedModesBCD5,%REG_BINARY%,16,00,12,00,00,00,00,00,12,80,10,24,00,00,00,00",
        "HKR,,DFPFreeSyncDefault,%REG_DWORD%,1",
        "HKR,,PP_WaitOnRegisterTimeout,%REG_DWORD%,0x2710",
        "HKR,,mobile_runtime_component_NA,%REG_SZ%,true",
        "HKR,,DalWFDEnable,%REG_DWORD%,1",
        "HKR,\"UMD\\DXVA\",ColorVibrance_DEF,%REG_SZ%,40",
        "HKR,,DALRULE_ALLOWMONITORRANGELIMITMODESCRT,%REG_DWORD%,0",
        "HKR,,LCDFreeSyncDefault,%REG_DWORD%,0x7",
        "HKR,,DalMinBrightnessMillinits,%REG_DWORD%,0x1388",
        "HKR,,DalFeatureEnablePsrSU,%REG_DWORD%,0",
        "HKR,,DalDisableZ10,%REG_DWORD%,1",
        "HKR,,EnableswGCForceAtcL24KbWa,%REG_DWORD%,1",
        "HKR,,DalWirelessDisplaySupport,%REG_DWORD%,1",
        "HKR,,DalDetectRequireHpdHigh,%REG_DWORD%,0",
        "HKR,,BDC7E3EAF1E855EFFD3A, %REG_BINARY%,9B,16,09,9B",
        "HKR,,PP_UserVariBrightLevel,%REG_DWORD%,3",
        "HKR,,Dal_UserVariBrightLevel,%REG_DWORD%,3",
    };
}
