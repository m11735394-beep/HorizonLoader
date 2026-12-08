using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using HorizonLoader.Models;

namespace HorizonLoader.Services;

public sealed class ModAutoRepairService
{
    private const int MaxAttempts=2;
    private const long MaxLogReadBytes=2L*1024L*1024L;
    private static readonly string[] RepairSignals={"__AMT.dll","RUNDEN_AI.dll","Config path not found","BadImageFormatException",".dll.disabled.disabled"};
    private readonly ModService _modService;
    public sealed record RepairCandidate(string ModId,string DisplayName,ModItem? CatalogMod,IReadOnlyList<string> Reasons);
    public sealed record RepairResult(string ModId,string DisplayName,int Attempt,bool Succeeded,bool Blocked,string Message);
    public sealed record RepairReport(IReadOnlyList<RepairResult> Results)
    {
        public int RepairedCount=>Results.Count(x=>x.Succeeded);
        public int BlockedCount=>Results.Count(x=>x.Blocked);
        public int ErrorCount=>Results.Count(x=>!x.Succeeded&&!x.Blocked);
    }

    public ModAutoRepairService(ModService modService)=>_modService=modService;

    public async Task<RepairReport> AnalyzeAndRepairAsync(AppConfig config,IReadOnlyList<ModItem> mods,CancellationToken ct=default)
    {
        if(!config.AutoRepairEnabled)return new(Array.Empty<RepairResult>());
        var candidates=await Task.Run(()=>AnalyzeLogs(config.GamePath,config.ModsPath,mods),ct);
        if(candidates.Count==0)return new(Array.Empty<RepairResult>());

        var catalog=mods.ToList();var results=new List<RepairResult>();
        foreach(var candidate in candidates)
        {
            ct.ThrowIfCancellationRequested();
            var before=config.GetModRepairAttempts(candidate.ModId);
            if(before>=MaxAttempts){results.Add(new(candidate.ModId,candidate.DisplayName,before,false,true,"Авто-лікар зупинений після двох спроб."));continue;}
            var catalogMod=candidate.CatalogMod??FindCatalogMod(candidate.ModId,catalog);
            if(catalogMod==null&&before>=1)
            {
                try{catalog.AddRange(await _modService.LoadCatalogAsync(config,ct));catalogMod=FindCatalogMod(candidate.ModId,catalog);}catch{}
            }
            var attempt=config.RecordModRepairAttempt(candidate.ModId);
            try
            {
                if(attempt==1)
                {
                    await _modService.RepairLegacyDisabledSuffixesAsync(config,ct);
                    await _modService.EnsureLegacyDependenciesAsync(catalog,config.GamePath,config.ModsPath,config.TargetGameVersion,ct);
                    EnsureConfigScaffolding(config,candidate.DisplayName);
                }
                else
                {
                    if(catalogMod==null)throw new InvalidOperationException("Чистий DLL моду не знайдено в каталозі або дзеркалі.");
                    await DownloadCleanModAsync(config,catalogMod,ct);EnsureConfigScaffolding(config,catalogMod.Name);
                }
                results.Add(new(candidate.ModId,candidate.DisplayName,attempt,true,false,attempt==1?"Базове відновлення виконано.":"Чистий DLL моду повторно завантажено."));
            }
            catch(OperationCanceledException){throw;}
            catch(Exception ex){results.Add(new(candidate.ModId,candidate.DisplayName,attempt,false,attempt>=MaxAttempts,attempt>=MaxAttempts?"Не вдалося відновити після двох спроб: "+ex.Message:ex.Message));}
        }
        await _modService.SaveConfigAsync(config);
        return new(results);
    }

    private async Task DownloadCleanModAsync(AppConfig config,ModItem mod,CancellationToken ct)
    {
        var existing=FindInstalledDllPaths(config,mod).ToArray();var backups=new List<(string Original,string Backup)>();
        try
        {
            foreach(var path in existing){ct.ThrowIfCancellationRequested();var backup=path+".repair-broken";try{File.Move(path,backup,true);backups.Add((path,backup));}catch{}}
            await _modService.DownloadModAsync(mod,string.IsNullOrWhiteSpace(config.ModsPath)?AppConfig.DocumentsModsPath:config.ModsPath,config.GamePath,ct,allowLegacy:true,ensureLegacyLoaders:true,targetGameVersion:config.TargetGameVersion,ensureLegacyDependencies:true);
            foreach(var b in backups){try{if(File.Exists(b.Backup))File.Delete(b.Backup);}catch{}}
        }
        catch
        {
            foreach(var b in backups){try{if(!File.Exists(b.Original)&&File.Exists(b.Backup))File.Move(b.Backup,b.Original,true);}catch{}}
            throw;
        }
    }

    private static IEnumerable<string> FindInstalledDllPaths(AppConfig config,ModItem mod)
    {
        var fileName=Path.GetFileName(mod.FileName??string.Empty);if(string.IsNullOrWhiteSpace(fileName))fileName=mod.Name+".dll";if(!fileName.EndsWith(".dll",StringComparison.OrdinalIgnoreCase))fileName+=".dll";
        var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? p){if(string.IsNullOrWhiteSpace(p))return;try{paths.Add(Path.GetFullPath(p));}catch{}}
        Add(mod.InstallPath);
        if(!string.IsNullOrWhiteSpace(config.GamePath)){Add(Path.Combine(config.GamePath,"BepInEx","plugins",fileName));Add(Path.Combine(config.GamePath,"BepInEx","plugins",Path.GetFileNameWithoutExtension(fileName),fileName));}
        Add(Path.Combine(AppConfig.DocumentsModsPath,fileName));if(!string.IsNullOrWhiteSpace(config.ModsPath))Add(Path.Combine(config.ModsPath,fileName));
        foreach(var p in paths.ToArray()){Add(p+".disabled");Add(p+".disabled.disabled");}
        return paths.Where(File.Exists);
    }

    private static void EnsureConfigScaffolding(AppConfig config,string? modName)
    {
        var safe=SanitizeModFolderName(modName);if(string.IsNullOrWhiteSpace(safe))return;
        var roots=new[]{AppConfig.DocumentsModsPath,string.IsNullOrWhiteSpace(config.GamePath)?string.Empty:Path.Combine(config.GamePath,"Mods"),config.ModsPath}.Where(p=>!string.IsNullOrWhiteSpace(p)).Distinct(StringComparer.OrdinalIgnoreCase);
        foreach(var root in roots)
        foreach(var dir in new[]{Path.Combine(root,"Config","Mod Settings",safe),Path.Combine(root,"Config",safe)})
        {
            Directory.CreateDirectory(dir);EnsureJson(Path.Combine(dir,"Config.json"));var translations=Path.Combine(dir,"Translations");Directory.CreateDirectory(translations);EnsureJson(Path.Combine(translations,"English.json"));
        }
    }

    private static void EnsureJson(string path)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if(File.Exists(path)){try{using var doc=System.Text.Json.JsonDocument.Parse(File.ReadAllText(path,Encoding.UTF8));return;}catch{}}
            File.WriteAllText(path,"{}",new UTF8Encoding(false));
        }catch{}
    }

    private static string SanitizeModFolderName(string? value)
    {
        var raw=value?.Trim()??string.Empty;if(raw.Length==0)return string.Empty;var invalid=Path.GetInvalidFileNameChars();var b=new StringBuilder(raw.Length);
        foreach(var ch in raw)b.Append(invalid.Contains(ch)||char.IsControl(ch)?'_':ch);
        return b.ToString().Trim().TrimEnd('.',' ');
    }

    private static IReadOnlyList<RepairCandidate> AnalyzeLogs(string gamePath,string modsPath,IReadOnlyList<ModItem> mods)
    {
        var logs=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if(!string.IsNullOrWhiteSpace(gamePath)){var p=Path.Combine(gamePath,"BepInEx","LogOutput.log");if(File.Exists(p))logs.Add(p);}
        foreach(var root in new[]{modsPath,AppConfig.DocumentsModsPath,string.IsNullOrWhiteSpace(gamePath)?string.Empty:Path.Combine(gamePath,"Mods")})
        {
            if(string.IsNullOrWhiteSpace(root)||!Directory.Exists(root))continue;
            try{foreach(var p in Directory.EnumerateFiles(root,"*.log",SearchOption.AllDirectories))logs.Add(p);}catch{}
        }

        var lookup=BuildModLookup(mods);var found=new Dictionary<string,(string Name,ModItem Mod,HashSet<string> Reasons)>(StringComparer.OrdinalIgnoreCase);
        foreach(var log in logs)
        foreach(var line in ReadLogTail(log).Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries))
        {
            var plugin=ExtractPluginName(line);
            if(!ContainsRepairSignal(line))continue;
            var mod=FindMatchingMod(plugin,lookup)??FindMatchingMod(Path.GetFileNameWithoutExtension(log),lookup);
            if(mod==null)continue;
            var key=GetRepairKey(mod);if(string.IsNullOrWhiteSpace(key))continue;
            if(!found.TryGetValue(key,out var entry))entry=(mod.Name,mod,new HashSet<string>(StringComparer.OrdinalIgnoreCase));
            entry.Reasons.Add(line.Trim());found[key]=entry;
        }
        return found.Select(x=>new RepairCandidate(x.Key,x.Value.Name,x.Value.Mod,x.Value.Reasons.Take(8).ToArray())).ToArray();
    }

    private static bool ContainsRepairSignal(string line)
    {
        var t=line??string.Empty;
        if(RepairSignals.Any(s=>t.Contains(s,StringComparison.OrdinalIgnoreCase)))return true;
        if(t.Contains("Config.json",StringComparison.OrdinalIgnoreCase)&&(t.Contains("corrupt",StringComparison.OrdinalIgnoreCase)||t.Contains("malformed",StringComparison.OrdinalIgnoreCase)||t.Contains("invalid",StringComparison.OrdinalIgnoreCase)||t.Contains("deserialize",StringComparison.OrdinalIgnoreCase)||t.Contains("parse",StringComparison.OrdinalIgnoreCase)||t.Contains("not found",StringComparison.OrdinalIgnoreCase)))return true;
        return t.Contains("Could not load file or assembly",StringComparison.OrdinalIgnoreCase)&&(t.Contains("__AMT",StringComparison.OrdinalIgnoreCase)||t.Contains("RUNDEN_AI",StringComparison.OrdinalIgnoreCase));
    }

    private static string ExtractPluginName(string line)
    {
        var m=Regex.Match(line??string.Empty,@"^\[[^\]:]+:\s*(?<name>[^\]]+)\]",RegexOptions.CultureInvariant);
        return m.Success?m.Groups["name"].Value.Trim():string.Empty;
    }

    private static string ReadLogTail(string path)
    {
        try
        {
            var info=new FileInfo(path);if(!info.Exists)return string.Empty;
            var count=(int)Math.Min(MaxLogReadBytes,info.Length);using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            if(count<info.Length)stream.Seek(-count,SeekOrigin.End);
            var bytes=new byte[count];var offset=0;while(offset<bytes.Length){var n=stream.Read(bytes,offset,bytes.Length-offset);if(n<=0)break;offset+=n;}
            return Encoding.UTF8.GetString(bytes,0,offset);
        }catch{return string.Empty;}
    }

    private static Dictionary<string,ModItem> BuildModLookup(IEnumerable<ModItem> mods)
    {
        var d=new Dictionary<string,ModItem>(StringComparer.OrdinalIgnoreCase);
        foreach(var m in mods)
        foreach(var value in new[]{m.Id,m.Name,m.FileName,m.InstallPath,m.DownloadUrl})
        {
            var key=ModService.NormalizeModKey(value);if(!string.IsNullOrWhiteSpace(key)&&!d.ContainsKey(key))d[key]=m;
        }
        return d;
    }

    private static ModItem? FindMatchingMod(string? value,IReadOnlyDictionary<string,ModItem> lookup)
    {
        var key=ModService.NormalizeModKey(value);if(string.IsNullOrWhiteSpace(key))return null;if(lookup.TryGetValue(key,out var exact))return exact;
        foreach(var pair in lookup)if(pair.Key.Contains(key,StringComparison.OrdinalIgnoreCase)||key.Contains(pair.Key,StringComparison.OrdinalIgnoreCase))return pair.Value;
        return null;
    }

    private static ModItem? FindCatalogMod(string id,IEnumerable<ModItem> mods)=>mods.FirstOrDefault(m=>string.Equals(GetRepairKey(m),id,StringComparison.OrdinalIgnoreCase));

    public static string GetRepairKey(ModItem mod)
    {
        foreach(var value in new[]{mod.Id,mod.FileName,mod.InstallPath,mod.Name})
        {
            var key=ModService.NormalizeModKey(value);if(!string.IsNullOrWhiteSpace(key))return key;
        }
        return string.Empty;
    }
}
