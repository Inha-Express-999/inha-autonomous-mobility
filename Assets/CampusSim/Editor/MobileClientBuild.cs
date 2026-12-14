using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class MobileClientBuild
{
    public static readonly string[] Scenes = {
        "Assets/CampusSim/Scenes/Mobile_Bootstrap.unity",
        "Assets/CampusSim/Scenes/CampusWorld.unity",
        "Assets/CampusSim/Scenes/CampusTerrain.unity",
        "Assets/CampusSim/Scenes/Mobile_Passenger.unity"
    };

    [MenuItem("InhaExpress/Build/Mobile Android APK")]
    public static void BuildAndroid()
    {
        if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android))
            throw new BuildFailedException("Install Android Build Support, SDK/NDK and OpenJDK for Unity " + Application.unityVersion + " in Unity Hub.");
        Build("artifacts/mobile-client/InhaMobil.apk", BuildTarget.Android);
    }

    [MenuItem("InhaExpress/Build/Mobile Windows Preview")]
    public static void BuildWindowsPreview() => Build(".utmp/mobile-client/InhaMobilMobile.exe",
        BuildTarget.StandaloneWindows64, captureVerification: true);

    [MenuItem("InhaExpress/Build/PC LAN Demo")]
    public static void BuildPcDemo() => Build("artifacts/pc_lan_demo/InhaMobil.exe", BuildTarget.StandaloneWindows64, false);

    [MenuItem("InhaExpress/Build/PC macOS LAN Demo")]
    public static void BuildMacDemo()
    {
        RequireAppleTarget(BuildTarget.StandaloneOSX);
        const string path = ".utmp/apple-demo/InhaMobil.app";
        Build(path, BuildTarget.StandaloneOSX, mobile: false);
        string version = File.ReadAllText("VERSION").Trim();
        WriteAppleBuildRecord(path + ".build-info.txt", version, version,
            PlayerSettings.macOS.buildNumber);
    }

    [MenuItem("InhaExpress/Build/Mobile iOS Xcode Project")]
    public static void BuildIosDemo()
    {
        RequireAppleTarget(BuildTarget.iOS);
        if (PlayerSettings.iOS.sdkVersion != iOSSdkVersion.DeviceSDK)
            throw new BuildFailedException("Select Device SDK in iOS Player Settings for an iPhone build.");

        const string path = ".utmp/apple-demo/iOS";
        const string buildNumber = "1";
        string version = File.ReadAllText("VERSION").Trim();
        string platformVersion = string.Join(".", version.Split('.').Take(3));
        var namedTarget = NamedBuildTarget.iOS;
        string previousIdentifier = PlayerSettings.GetApplicationIdentifier(namedTarget);
        string previousBuildNumber = PlayerSettings.iOS.buildNumber;
        string previousTeam = PlayerSettings.iOS.appleDeveloperTeamID;
        bool previousSigning = PlayerSettings.iOS.appleEnableAutomaticSigning;
        try
        {
            PlayerSettings.SetApplicationIdentifier(namedTarget, "kr.ac.inha.inhamobil.demo");
            PlayerSettings.iOS.buildNumber = buildNumber;
            PlayerSettings.iOS.appleDeveloperTeamID = "";
            PlayerSettings.iOS.appleEnableAutomaticSigning = false;
            Build(path, BuildTarget.iOS);
            ConfigureIosPlist(Path.Combine(path, "Info.plist"), version, platformVersion);
            DisableUserScriptSandboxing(Path.Combine(path, "Unity-iPhone.xcodeproj", "project.pbxproj"));
            WriteAppleBuildRecord(Path.Combine(path, "build-info.txt"), version, platformVersion, buildNumber);
            Debug.Log($"iOS LAN demo: project={version}, CFBundleShortVersionString={platformVersion}, " +
                $"CFBundleVersion={buildNumber}, Unity={Application.unityVersion}. Sign Unity-iPhone in Xcode.");
        }
        finally
        {
            PlayerSettings.SetApplicationIdentifier(namedTarget, previousIdentifier);
            PlayerSettings.iOS.buildNumber = previousBuildNumber;
            PlayerSettings.iOS.appleDeveloperTeamID = previousTeam;
            PlayerSettings.iOS.appleEnableAutomaticSigning = previousSigning;
        }
    }

    private static void RequireAppleTarget(BuildTarget target)
    {
        if (Application.platform != RuntimePlatform.OSXEditor ||
            !BuildPipeline.IsBuildTargetSupported(BuildPipeline.GetBuildTargetGroup(target), target))
            throw new BuildFailedException("Use the Mac Unity Editor with the corresponding build support installed.");
        if (EditorUserBuildSettings.activeBuildTarget != target)
            throw new BuildFailedException($"Activate {target} in File > Build Profiles, then run the demo build menu again.");
    }

    private static void ConfigureIosPlist(string path, string version, string platformVersion)
    {
        var document = XDocument.Load(path);
        var root = document.Root?.Element("dict") ?? throw new BuildFailedException("Missing iOS Info.plist dictionary.");
        SetPlistEntry(root, "CFBundleShortVersionString", new XElement("string", platformVersion));
        SetPlistEntry(root, "InhaProjectVersion", new XElement("string", version));
        SetPlistEntry(root, "NSLocalNetworkUsageDescription", new XElement("string",
            "같은 Wi-Fi에 연결된 Inha Mobil 관제 서버에 차량을 호출하고 운송 상태를 확인합니다."));

        var transport = GetPlistDictionary(root, "NSAppTransportSecurity");
        SetPlistEntry(transport, "NSAllowsLocalNetworking", new XElement("true"));
        var domains = GetPlistDictionary(transport, "NSExceptionDomains");
        foreach (string subnet in new[] { "10.0.0.0/8", "172.16.0.0/12", "192.168.0.0/16" })
        {
            var domain = GetPlistDictionary(domains, subnet);
            SetPlistEntry(domain, "NSExceptionAllowsInsecureHTTPLoads", new XElement("true"));
        }
        if (document.DocumentType != null && string.IsNullOrEmpty(document.DocumentType.InternalSubset))
            document.DocumentType.InternalSubset = null;
        document.Save(path);
    }

    /// <summary>Allows Unity's il2cpp build phase to read/write its temp artifacts under Xcode 15+.</summary>
    private static void DisableUserScriptSandboxing(string path)
    {
        if (!File.Exists(path)) return;
        string content = File.ReadAllText(path);
        string updated = content.Replace("ENABLE_USER_SCRIPT_SANDBOXING = YES;", "ENABLE_USER_SCRIPT_SANDBOXING = NO;");
        if (updated != content) File.WriteAllText(path, updated);
    }

    private static XElement GetPlistDictionary(XElement dictionary, string name)
    {
        var value = FindPlistKey(dictionary, name)?.ElementsAfterSelf().FirstOrDefault();
        if (value?.Name == "dict") return value;
        var child = new XElement("dict");
        SetPlistEntry(dictionary, name, child);
        return child;
    }

    private static XElement FindPlistKey(XElement dictionary, string name) =>
        dictionary.Elements("key").FirstOrDefault(entry => entry.Value == name);

    private static void SetPlistEntry(XElement dictionary, string name, XElement value)
    {
        var key = FindPlistKey(dictionary, name);
        if (key == null)
            dictionary.Add(new XElement("key", name), value);
        else
            key.ElementsAfterSelf().First().ReplaceWith(value);
    }

    private static void WriteAppleBuildRecord(string path, string version, string platformVersion, string buildNumber)
    {
        string commit = "unavailable";
        try
        {
            var info = new System.Diagnostics.ProcessStartInfo("git", "rev-parse HEAD")
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true
            };
            using (var process = System.Diagnostics.Process.Start(info))
            {
                if (process != null && process.WaitForExit(5000) && process.ExitCode == 0)
                    commit = process.StandardOutput.ReadToEnd().Trim();
            }
        }
        catch (System.ComponentModel.Win32Exception error)
        {
            Debug.LogWarning("Git commit unavailable for Apple demo build: " + error.Message);
        }
        File.WriteAllLines(path, new[] { $"project_version={version}", $"platform_version={platformVersion}",
            $"build_number={buildNumber}", $"unity_editor={Application.unityVersion}", $"source_head={commit}" });
    }

    internal static BuildReport Build(string path, BuildTarget target, bool mobile = true, string[] sceneOverride = null,
        bool captureVerification = false)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Stop Play before building.");
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var previousHttp = PlayerSettings.insecureHttpOption;
        string previousVersion = PlayerSettings.bundleVersion;
        bool previousInternet = PlayerSettings.Android.forceInternetPermission;
        var previousOrientation = PlayerSettings.defaultInterfaceOrientation;
        int previousWidth = PlayerSettings.defaultScreenWidth, previousHeight = PlayerSettings.defaultScreenHeight;
        bool previousResizable = PlayerSettings.resizableWindow;
        var previousFullscreen = PlayerSettings.fullScreenMode;
        bool previousNative = PlayerSettings.defaultIsNativeResolution;
        var graphicsFiles = new Dictionary<string, byte[]>();
        foreach (var file in new[] { "Assets/Settings/PC_RPAsset.asset", "Assets/Settings/Mobile_RPAsset.asset", "Assets/Settings/UniversalRenderPipelineGlobalSettings.asset" })
            if (File.Exists(file)) graphicsFiles.Add(file, File.ReadAllBytes(file));
        try
        {
            // The demonstration server is HTTP on a private LAN. Keep this explicit in the mobile build.
            PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed;
            PlayerSettings.Android.forceInternetPermission = true;
            if (mobile) PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;
            PlayerSettings.bundleVersion = File.ReadAllText("VERSION").Trim();
            if (target == BuildTarget.StandaloneWindows64 && mobile)
            {
                PlayerSettings.defaultScreenWidth = 390; PlayerSettings.defaultScreenHeight = 844;
                PlayerSettings.fullScreenMode = FullScreenMode.Windowed; PlayerSettings.resizableWindow = true;
            }
            else if (!mobile && (target == BuildTarget.StandaloneWindows64 || target == BuildTarget.StandaloneOSX))
            {
                // PC operator: a resizable 16:9 window (drag the border; Alt+Enter still toggles fullscreen).
                PlayerSettings.defaultIsNativeResolution = false;
                PlayerSettings.defaultScreenWidth = 1600; PlayerSettings.defaultScreenHeight = 900;
                PlayerSettings.fullScreenMode = FullScreenMode.Windowed; PlayerSettings.resizableWindow = true;
                PlayerSettings.allowFullscreenSwitch = true;
            }
            var scenes = sceneOverride ?? (mobile ? Scenes : new[] {
                "Assets/CampusSim/Scenes/PC_Bootstrap.unity", "Assets/CampusSim/Scenes/CampusWorld.unity",
                "Assets/CampusSim/Scenes/CampusTerrain.unity", "Assets/CampusSim/Scenes/PC_Operator.unity" });
            BuildReport report;
            using (Il2CppVersionHeaderGuard.HideFor(target))
            report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes, locationPathName = path, target = target,
                subtarget = (int)StandaloneBuildSubtarget.Player, options = BuildOptions.None,
                extraScriptingDefines = captureVerification ? new[] { "INHA_CAPTURE_VERIFICATION" } : Array.Empty<string>()
            });
            if (report.summary.result != BuildResult.Succeeded)
                throw new BuildFailedException("Client build failed: " + report.summary.result);
            if (sceneOverride == null)
                Debug.Log((mobile ? "CAMPUS_MOBILE_BUILD_SUCCEEDED " : "CAMPUS_PC_LAN_BUILD_SUCCEEDED ") + report.summary.outputPath);
            return report;
        }
        finally
        {
            PlayerSettings.insecureHttpOption = previousHttp;
            PlayerSettings.bundleVersion = previousVersion;
            PlayerSettings.Android.forceInternetPermission = previousInternet;
            PlayerSettings.defaultInterfaceOrientation = previousOrientation;
            PlayerSettings.defaultScreenWidth = previousWidth; PlayerSettings.defaultScreenHeight = previousHeight;
            PlayerSettings.fullScreenMode = previousFullscreen; PlayerSettings.resizableWindow = previousResizable;
            PlayerSettings.defaultIsNativeResolution = previousNative;
            AssetDatabase.DisallowAutoRefresh();
            try
            {
                foreach (var pair in graphicsFiles)
                {
                    if (File.ReadAllBytes(pair.Key).SequenceEqual(pair.Value)) continue;
                    File.WriteAllBytes(pair.Key, pair.Value);
                    AssetDatabase.ImportAsset(pair.Key, ImportAssetOptions.ForceUpdate);
                    EditorUtility.ClearDirty(AssetDatabase.LoadMainAssetAtPath(pair.Key));
                }
            }
            finally { AssetDatabase.AllowAutoRefresh(); }
        }
    }
}
