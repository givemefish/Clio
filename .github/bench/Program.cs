using System.Diagnostics; using Clio.Application; using Clio.Import; using Clio.Storage;
var root=Path.Combine(Path.GetTempPath(),"cliobench"); int rows=int.Parse(args[0]), batch=int.Parse(args[1]); int cancelAt=args.Length>2?int.Parse(args[2]):0;
var dir=Path.Combine(root,"data"); Directory.CreateDirectory(dir);
var files=Enumerable.Range(0,8).Select(i=>$"{dir}/W3SVC{i}-{rows}.log").ToArray();
for(int f=0;f<8;f++) if(!File.Exists(files[f])){ using var w=new StreamWriter(files[f]); w.WriteLine("#Fields: date time s-ip cs-method cs-uri-stem cs-uri-query s-port cs-username c-ip cs(User-Agent) cs(Referer) sc-status sc-substatus sc-win32-status time-taken");
 var t=new DateTime(2026,8,1); for(int n=0;n<rows/8;n++) w.WriteLine($"{t.AddSeconds(n%86400):yyyy-MM-dd HH:mm:ss} 192.0.2.{f+1} GET /api/orders/{n%5000} id={n} 443 - 198.51.100.{n%250} Mozilla/5.0+(Windows+NT+10.0;+Win64;+x64)+AppleWebKit/537.36 https://shop.example/ 200 0 0 {n%900}"); }
var rules=new JsonSourceRuleStore(Path.Combine(root,"rules.json"));
await using var store=new DuckDbSessionStore(args.Length>3?args[3]:Path.Combine(root,"sessions"));
var sw=Stopwatch.StartNew(); var prep=await new SourcePreparer(rules).PrepareAsync(new(files),default); var p=sw.ElapsedMilliseconds;
using var cts=new CancellationTokenSource(); long c=0;
sw.Restart(); var o=await new ImportService(store,rules,new ImportOptions{BatchRows=batch}).ImportAsync(new(prep.Sources,[]),new P(x=>{ if(cancelAt>0&&c==0&&x.RequestCount>=cancelAt){c=sw.ElapsedMilliseconds;cts.Cancel();}}),cts.Token);
Console.WriteLine($"rows={rows} batch={batch} {o.GetType().Name} {(o as ImportOutcome.Failed)?.Reason} leftover={Directory.GetDirectories(args.Length>3?args[3]:Path.Combine(root,"sessions")).Length} prepare={p}ms total={sw.Elapsed.TotalSeconds:F1}s {(c>0?$"cancel->released {sw.ElapsedMilliseconds-c}ms":"")} MB={files.Sum(f=>new FileInfo(f).Length)/1e6:F0} peak={Process.GetCurrentProcess().PeakWorkingSet64/1e6:F0}MB");
class P(Action<ImportProgress> h):IProgress<ImportProgress>{public void Report(ImportProgress v)=>h(v);}
