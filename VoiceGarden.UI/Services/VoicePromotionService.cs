using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using Microsoft.Win32;

namespace VoiceGarden.UI.Services;

/// <summary>
/// Promotes voices to HKLM as SAPI voice tokens. Requires elevation.
/// Uses a helper process approach: writes a temp .reg file and imports it elevated,
/// or directly writes to HKLM if already elevated.
/// </summary>
public static class VoicePromotionService
{
    private const string SapiTokensRoot = @"SOFTWARE\Microsoft\Speech\Voices\Tokens";
    private const string OneCoreTokensRoot = @"SOFTWARE\Microsoft\Speech_OneCore\Voices\Tokens";
    private const string TtsEngineClsid = "{013AB33B-AD1A-401C-8BEE-F6E2B046A94E}";

    public class PromotedVoice
    {
        public string TokenName { get; set; } = "";
        public string Engine { get; set; } = "";
        public string VoiceId { get; set; } = "";
        public string DisplayName { get; set; } = "";
    }

    public static bool IsRunningAsAdmin()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    /// <summary>
    /// List all promoted cloud/sherpa voices in HKLM.
    /// </summary>
    public static List<PromotedVoice> ListPromoted()
    {
        var result = new List<PromotedVoice>();
        using var key = Registry.LocalMachine.OpenSubKey(SapiTokensRoot);
        if (key == null) return result;

        foreach (var name in key.GetSubKeyNames())
        {
            if (!name.StartsWith("Cloud-", StringComparison.OrdinalIgnoreCase) &&
                !name.StartsWith("Sherpa-", StringComparison.OrdinalIgnoreCase) &&
                !name.StartsWith("Clone-", StringComparison.OrdinalIgnoreCase) &&
                !name.StartsWith("Local-", StringComparison.OrdinalIgnoreCase))
                continue;

            var pv = new PromotedVoice { TokenName = name };
            using var tokenKey = key.OpenSubKey(name);
            if (tokenKey?.GetValue("") is string desc)
                pv.DisplayName = desc;

            using var cfgKey = tokenKey?.OpenSubKey("VoiceGardenConfig");
            if (cfgKey != null)
            {
                pv.Engine = cfgKey.GetValue("EngineType") as string ?? "";
                pv.VoiceId = cfgKey.GetValue("Voice") as string ??
                             cfgKey.GetValue("VoiceId") as string ?? "";
            }
            result.Add(pv);
        }
        return result;
    }

    /// <summary>
    /// Promote a single voice to HKLM. Requires admin.
    /// The primary token carries the voice's real language (when the wrapper
    /// reports one we can map); alias tokens are added per the Advanced
    /// settings so English-only and RTL-capable apps can find the voice.
    /// </summary>
    public static bool Promote(string engine, string voiceId, string key, string? region = null,
        string? language = null, string? gender = null)
    {
        var tokenName = $"Cloud-{engine}-{voiceId}".Replace("/", "_").Replace("\\", "_");
        var (locale, langId) = ResolveLocale(language);
        var genderValue = gender is "Male" or "Female" ? gender : "Neutral";

        try
        {
            WriteCloudToken(SapiTokensRoot, tokenName, engine, voiceId, key, region, locale, langId,
                genderValue, aliasMarker: null);
            WriteCloudOneCoreToken(tokenName, engine, voiceId, key, region, locale, langId, genderValue,
                aliasMarker: null);

            foreach (var alias in SapiAliasSettings.AliasesFor(language))
            {
                WriteCloudToken(SapiTokensRoot, tokenName + alias.suffix, engine, voiceId, key, region,
                    alias.locale, alias.langId, genderValue, alias.marker);
                WriteCloudOneCoreToken(tokenName + alias.suffix, engine, voiceId, key, region,
                    alias.locale, alias.langId, genderValue, alias.marker);
            }

            // Azure backward compatibility: also save to Enumerator
            if (engine.Equals("azure", StringComparison.OrdinalIgnoreCase))
            {
                using var enumKey = Registry.CurrentUser.CreateSubKey(
                    @"SOFTWARE\VoiceGardenSAPIAdapter\Enumerator", writable: true);
                enumKey?.SetValue("AzureVoiceKey", key, RegistryValueKind.String);
                if (!string.IsNullOrEmpty(region))
                    enumKey?.SetValue("AzureVoiceRegion", region, RegistryValueKind.String);
            }

            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch
        {
            return false;
        }
    }

    internal static (string locale, string langId) ResolveLocale(string? language) =>
        SapiLanguage.TryResolve(language, out var locale, out var langId)
            ? (locale, langId)
            : (SapiLanguage.EnUsLocale, SapiLanguage.EnUsLangId);

    /// <summary>
    /// The locale a voice's name begins with, where it begins with one:
    /// "de-DE-KatjaNeural" and "zh-CN-liaoning-XiaobeiNeural" are Microsoft's
    /// way of naming a voice for its locale. Empty for any other name.
    /// </summary>
    public static string LocaleOfVoiceName(string? voiceId)
    {
        if (string.IsNullOrEmpty(voiceId)) return "";
        var match = System.Text.RegularExpressions.Regex.Match(voiceId,
            @"^(?<locale>[a-z]{2,3}(?:-[A-Za-z]{4})?-(?:[A-Z]{2}|\d{3}))(?:-|$)");
        return match.Success ? match.Groups["locale"].Value : "";
    }

    /// <summary>
    /// Voices installed before this release could be registered as en-US
    /// whatever they spoke. The speech runtime describes a cloud voice's
    /// language in words — "German (Germany) [de-DE]" — which could not be
    /// read as a language, and the command line passed none at all. Each
    /// installed cloud voice whose name begins with its locale, and whose
    /// recorded language is not that, is promoted again, which rewrites its
    /// tokens with the right one. Returns how many were.
    /// </summary>
    /// <remarks>
    /// Writing HKLM needs the administrator. Without it the first rewrite is
    /// refused, and the count of what was fixed before that is returned.
    /// </remarks>
    public static int RepairPromotedCloudLanguages()
    {
        var repaired = 0;
        try
        {
            foreach (var voice in ListPromoted())
            {
                if (!voice.TokenName.StartsWith("Cloud-", StringComparison.OrdinalIgnoreCase)) continue;
                if (IsAlias(voice.TokenName)) continue;   // written again with the voice it belongs to
                var own = LocaleOfVoiceName(voice.VoiceId);
                if (own.Length == 0 || !SapiLanguage.TryResolve(own, out _, out var langId)) continue;
                if (!TryReadRecordedLanguage(voice.TokenName, out var recorded, out var gender, out var key, out var region)) continue;
                if (string.Equals(recorded, langId, StringComparison.OrdinalIgnoreCase)) continue;

                if (!Promote(voice.Engine.ToLowerInvariant(), voice.VoiceId, key, region, own, gender))
                    break;
                repaired++;
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException or InvalidOperationException)
        {
            // Not the administrator, or a token could not be rewritten: keep what was fixed.
        }
        return repaired;
    }

    private static bool IsAlias(string tokenName)
    {
        using var token = Registry.LocalMachine.OpenSubKey($@"{SapiTokensRoot}\{tokenName}");
        return token?.GetValue(SapiLanguage.AliasMarkerValue) != null;
    }

    /// <summary>What an installed voice's tokens record: its language, gender, and credentials.</summary>
    private static bool TryReadRecordedLanguage(string tokenName, out string language, out string gender, out string key, out string region)
    {
        language = gender = key = region = "";
        using var token = Registry.LocalMachine.OpenSubKey($@"{SapiTokensRoot}\{tokenName}");
        if (token == null) return false;
        using var config = token.OpenSubKey("VoiceGardenConfig");
        using var attributes = token.OpenSubKey("Attributes");
        if (config == null || attributes == null) return false;
        language = attributes.GetValue("Language") as string ?? "";
        gender = attributes.GetValue("Gender") as string ?? "";
        key = config.GetValue("Key") as string ?? "";
        region = config.GetValue("Region") as string ?? "";
        return true;
    }

    private static void WriteCloudToken(string tokensRoot, string tokenName, string engine, string voiceId,
        string key, string? region, string locale, string langId, string genderValue, string? aliasMarker)
    {
        var tokenPath = $@"{tokensRoot}\{tokenName}";
        var friendlyName = $"{Cap(engine)} {voiceId}" + (aliasMarker != null ? $" ({aliasMarker} alias)" : "");

        using var token = Registry.LocalMachine.CreateSubKey(tokenPath, writable: true);
        if (token == null) throw new InvalidOperationException("Cannot create HKLM token");

        token.SetValue("", friendlyName, RegistryValueKind.String);
        token.SetValue("CLSID", TtsEngineClsid, RegistryValueKind.String);
        if (aliasMarker != null)
            token.SetValue(SapiLanguage.AliasMarkerValue, aliasMarker, RegistryValueKind.String);

        using var config = token.CreateSubKey("VoiceGardenConfig", writable: true);
        config.SetValue("EngineType", Cap(engine), RegistryValueKind.String);
        config.SetValue("Voice", voiceId, RegistryValueKind.String);
        config.SetValue("Key", key ?? "", RegistryValueKind.String);
        if (!string.IsNullOrEmpty(region))
            config.SetValue("Region", region, RegistryValueKind.String);
        config.SetValue("IsCloudVoice", 1, RegistryValueKind.DWord);

        using var attrs = token.CreateSubKey("Attributes", writable: true);
        attrs.SetValue("Name", voiceId, RegistryValueKind.String);
        attrs.SetValue("Gender", genderValue, RegistryValueKind.String);
        attrs.SetValue("Age", "Adult", RegistryValueKind.String);
        attrs.SetValue("Language", langId, RegistryValueKind.String);
        attrs.SetValue("Locale", locale, RegistryValueKind.String);
        attrs.SetValue("Vendor", Cap(engine), RegistryValueKind.String);
        attrs.SetValue("VoiceGardenType", "Cloud", RegistryValueKind.String);
    }

    private static void WriteCloudOneCoreToken(string tokenName, string engine, string voiceId,
        string key, string? region, string locale, string langId, string genderValue, string? aliasMarker)
    {
        var oneCorePath = $@"{OneCoreTokensRoot}\{tokenName}";
        var friendlyName = $"{Cap(engine)} {voiceId}" + (aliasMarker != null ? $" ({aliasMarker} alias)" : "");

        using var ocToken = Registry.LocalMachine.CreateSubKey(oneCorePath, writable: true);
        if (ocToken == null) return;

        ocToken.SetValue("", friendlyName, RegistryValueKind.String);
        ocToken.SetValue("CLSID", TtsEngineClsid, RegistryValueKind.String);

        using var ocConfig = ocToken.CreateSubKey("VoiceGardenConfig", writable: true);
        ocConfig.SetValue("EngineType", Cap(engine), RegistryValueKind.String);
        ocConfig.SetValue("Voice", voiceId, RegistryValueKind.String);
        ocConfig.SetValue("Key", key ?? "", RegistryValueKind.String);
        if (!string.IsNullOrEmpty(region))
            ocConfig.SetValue("Region", region, RegistryValueKind.String);
        ocConfig.SetValue("ErrorMode", 0, RegistryValueKind.DWord);

        using var ocAttrs = ocToken.CreateSubKey("Attributes", writable: true);
        ocAttrs.SetValue("Name", voiceId, RegistryValueKind.String);
        ocAttrs.SetValue("Gender", genderValue, RegistryValueKind.String);
        ocAttrs.SetValue("Age", "Adult", RegistryValueKind.String);
        ocAttrs.SetValue("Language", langId, RegistryValueKind.String);
        ocAttrs.SetValue("Locale", locale, RegistryValueKind.String);
        ocAttrs.SetValue("Vendor", Cap(engine), RegistryValueKind.String);
    }

    /// <summary>
    /// Promote via elevated .reg file import (when not running as admin).
    /// EngineConfig.exe was removed — this replaces it. The primary token
    /// carries the voice's real language; aliases follow the Advanced settings.
    /// </summary>
    public static int PromoteElevated(string engine, string voiceId, string key, string? region = null,
        string? gender = null, string? language = null)
    {
        // Try direct first (works if HKLM is writable without UAC)
        if (Promote(engine, voiceId, key, region, language, gender))
            return 0;

        var genderValue = gender is "Male" or "Female" ? gender : "Neutral";
        var (locale, langId) = ResolveLocale(language);

        // Generate .reg file and import elevated
        var tokenName = $"Cloud-{engine}-{voiceId}".Replace("/", "_").Replace("\\", "_");
        var lines = new List<string> { "Windows Registry Editor Version 5.00", "" };

        // Rebuild aliases from scratch so settings changes apply on re-promote
        foreach (var alias in SapiAliasSettings.AliasesFor(language))
        {
            lines.Add($"[-HKEY_LOCAL_MACHINE\\{SapiTokensRoot}\\{tokenName}{alias.suffix}]");
            lines.Add($"[-HKEY_LOCAL_MACHINE\\{OneCoreTokensRoot}\\{tokenName}{alias.suffix}]");
        }

        AppendCloudTokenToReg(lines, tokenName, engine, voiceId, key, region, locale, langId, genderValue, null);

        foreach (var alias in SapiAliasSettings.AliasesFor(language))
        {
            AppendCloudTokenToReg(lines, tokenName + alias.suffix, engine, voiceId, key, region,
                alias.locale, alias.langId, genderValue, alias.marker);
        }

        var regDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "VoiceGardenSAPIAdapter");
        Directory.CreateDirectory(regDir);
        var regPath = Path.Combine(regDir, "promote_voice.reg");
        File.WriteAllLines(regPath, lines, System.Text.Encoding.Unicode); // regedit's own encoding: reg.exe reads BOM-less UTF-8 as ANSI

        try
        {
            var psi = new ProcessStartInfo("reg.exe", $"import \"{regPath}\"")
            {
                Verb = "runas",
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                CreateNoWindow = true,
            };
            var p = Process.Start(psi);
            // No time limit: the user answers the UAC prompt in their own time,
            // and the .reg file must still exist when reg.exe reads it. A
            // timed-out wait threw from ExitCode under the open prompt.
            p?.WaitForExit();
            var rc = p?.ExitCode ?? -1;
            TryDelete(regPath);
            return rc;
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            TryDelete(regPath);
            return -2; // UAC cancelled
        }
        catch (Exception)
        {
            TryDelete(regPath);
            return -1;
        }
    }

    private static void AppendCloudTokenToReg(List<string> lines, string tokenName, string engine, string voiceId,
        string key, string? region, string locale, string langId, string genderValue, string? aliasMarker)
    {
        var cap = System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(engine.ToLowerInvariant());
        var friendlyName = $"{cap} {voiceId}" + (aliasMarker != null ? $" ({aliasMarker} alias)" : "");

        // Legacy SAPI token
        var path = $@"HKEY_LOCAL_MACHINE\{SapiTokensRoot}\{tokenName}";
        lines.Add($"[{path}]");
        lines.Add($"@=\"{friendlyName}\"");
        lines.Add($"\"CLSID\"=\"{TtsEngineClsid}\"");
        if (aliasMarker != null)
            lines.Add($"\"{SapiLanguage.AliasMarkerValue}\"=\"{aliasMarker}\"");
        lines.Add($"[{path}\\VoiceGardenConfig]");
        lines.Add($"\"EngineType\"=\"{cap}\"");
        lines.Add($"\"Voice\"=\"{voiceId}\"");
        lines.Add($"\"Key\"=\"{key ?? ""}\"");
        if (!string.IsNullOrEmpty(region)) lines.Add($"\"Region\"=\"{region}\"");
        lines.Add($"\"IsCloudVoice\"=dword:00000001");
        lines.Add($"\"ErrorMode\"=dword:00000000");
        lines.Add($"[{path}\\Attributes]");
        lines.Add($"\"Name\"=\"{voiceId}\"");
        lines.Add($"\"Gender\"=\"{genderValue}\"");
        lines.Add("\"Age\"=\"Adult\"");
        lines.Add($"\"Language\"=\"{langId}\"");
        lines.Add($"\"Locale\"=\"{locale}\"");
        lines.Add($"\"Vendor\"=\"{cap}\"");
        lines.Add("");

        // Speech_OneCore token (Chrome/Edge)
        var ocPath = $@"HKEY_LOCAL_MACHINE\{OneCoreTokensRoot}\{tokenName}";
        lines.Add($"[{ocPath}]");
        lines.Add($"@=\"{friendlyName}\"");
        lines.Add($"\"CLSID\"=\"{TtsEngineClsid}\"");
        lines.Add($"[{ocPath}\\VoiceGardenConfig]");
        lines.Add($"\"EngineType\"=\"{cap}\"");
        lines.Add($"\"Voice\"=\"{voiceId}\"");
        lines.Add($"\"Key\"=\"{key ?? ""}\"");
        if (!string.IsNullOrEmpty(region)) lines.Add($"\"Region\"=\"{region}\"");
        lines.Add($"\"ErrorMode\"=dword:00000000");
        lines.Add($"[{ocPath}\\Attributes]");
        lines.Add($"\"Name\"=\"{voiceId}\"");
        lines.Add($"\"Gender\"=\"{genderValue}\"");
        lines.Add("\"Age\"=\"Adult\"");
        lines.Add($"\"Language\"=\"{langId}\"");
        lines.Add($"\"Locale\"=\"{locale}\"");
        lines.Add($"\"Vendor\"=\"{cap}\"");
        lines.Add("");
    }

    /// <summary>
    /// Remove a promoted voice and its alias tokens from HKLM.
    /// </summary>
    public static bool Unpromote(string tokenName)
    {
        // DeleteSubKeyTree(.., throwOnMissingSubKey: false) also returns
        // silently when the key cannot be opened for writing — i.e. when the
        // process is not elevated. That read as success, so the caller
        // announced a removal that never happened and skipped the elevated
        // import. Say so instead: ask before, and look afterwards.
        if (!CanWriteTokenRoots()) return false;
        try
        {
            foreach (var name in TokenNameFamily(tokenName))
            {
                Registry.LocalMachine.DeleteSubKeyTree($@"{SapiTokensRoot}\{name}", throwOnMissingSubKey: false);
                Registry.LocalMachine.DeleteSubKeyTree($@"{OneCoreTokensRoot}\{name}", throwOnMissingSubKey: false);
                if (TokenExists(name)) return false;
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TokenExists(string name) =>
        Registry.LocalMachine.OpenSubKey($@"{SapiTokensRoot}\{name}") != null
        || Registry.LocalMachine.OpenSubKey($@"{OneCoreTokensRoot}\{name}") != null;

    /// <summary>
    /// Whether this process can delete from the token roots. A root that
    /// does not exist holds nothing to delete; one that cannot be opened for
    /// writing means the process is not elevated.
    /// </summary>
    private static bool CanWriteTokenRoots()
    {
        try
        {
            using var sapi = Registry.LocalMachine.OpenSubKey(SapiTokensRoot, writable: true);
            using var oneCore = Registry.LocalMachine.OpenSubKey(OneCoreTokensRoot, writable: true);
            return true;
        }
        catch (System.Security.SecurityException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>A voice's primary token name plus its alias token names.</summary>
    private static string[] TokenNameFamily(string tokenName) => new[]
    {
        tokenName,
        tokenName + SapiLanguage.EnUsAliasSuffix,
        tokenName + SapiLanguage.ArabicAliasSuffix,
    };

    public static int UnpromoteElevated(string tokenName)
    {
        if (Unpromote(tokenName))
            return 0;

        // One elevated .reg import deleting the whole token family from both trees.
        try
        {
            var lines = new List<string> { "Windows Registry Editor Version 5.00", "" };
            foreach (var name in TokenNameFamily(tokenName))
            {
                lines.Add($"[-HKEY_LOCAL_MACHINE\\{SapiTokensRoot}\\{name}]");
                lines.Add($"[-HKEY_LOCAL_MACHINE\\{OneCoreTokensRoot}\\{name}]");
            }

            var regDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "VoiceGardenSAPIAdapter");
            Directory.CreateDirectory(regDir);
            var regPath = Path.Combine(regDir, "unpromote_voice.reg");
            File.WriteAllLines(regPath, lines, System.Text.Encoding.Unicode); // regedit's own encoding: reg.exe reads BOM-less UTF-8 as ANSI

            try
            {
                var psi = new ProcessStartInfo("reg.exe", $"import \"{regPath}\"")
                {
                    Verb = "runas",
                    UseShellExecute = true,
                    WindowStyle = ProcessWindowStyle.Hidden,
                    CreateNoWindow = true,
                };
                var p = Process.Start(psi);
                p?.WaitForExit(); // as above: no time limit on the UAC prompt
                var rc = p?.ExitCode ?? -1;
                return rc == 0 ? 0 : -1;
            }
            finally
            {
                TryDelete(regPath);
            }
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return -2; // UAC cancelled — the voice is still installed, by the user's choice
        }
        catch
        {
            return -1;
        }
    }

    private static string Cap(string s) =>
        System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(s.ToLowerInvariant());

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
