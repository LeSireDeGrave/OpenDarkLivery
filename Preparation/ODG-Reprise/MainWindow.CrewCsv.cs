// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using Microsoft.VisualBasic.FileIO;
using OpenDarkLivery.Candidate.Core;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private sealed record CsvLink(string File,string[] Headers,string[] Mapping,Dictionary<Guid,string> Baseline,Guid[] Cars);
    private sealed record CsvCar(Guid Id,string Name,string Number,CrewMode Mode,Guid[] Members,Guid? Team,string Category,string Sponsor);
    private sealed record CsvTable(string[] Headers,List<string[]> Rows,string Separator);
    private const string CsvHeader="pilote_id;equipe_id;equipage_id;equipe;equipe_court;variante;mode;numero_voiture;role;ordre;prenom;nom;nom_affichage;pseudo;initiales;pays;numero_favori;sponsor;categorie;drapeau;sponsors_equipe;sponsor_voiture";
    private static readonly string[] CsvKeys=CsvHeader.Split(';');
    private static Guid CsvId(string kind,string value)
    {
        if(Guid.TryParse(value,out var id)&&id!=Guid.Empty)return id;
        var hash=System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(kind+"|"+value));
        return new Guid(hash.AsSpan(0,16));
    }
    private static CsvTable ReadCsv(string path)
    {
        if(!File.Exists(path))throw new IOException("CSV indisponible. Utilisez Lier pour retrouver le fichier ou retirez le lien. Les données sont conservées.");
        if(new FileInfo(path).Length>16*1024*1024)throw new IOException("CSV trop volumineux.");
        using var reader=new StreamReader(path,new UTF8Encoding(true,true),false);
        var header=reader.ReadLine()??throw new IOException("Fichier vide.");
        bool quoted=false;
        var sep=";";
        foreach(var c in header)
        {
            if(c=='"')quoted=!quoted;
            if(!quoted&&c is ';' or ','){sep=c.ToString();break;}
        }
        using var parser=new TextFieldParser(path,new UTF8Encoding(true,true),false){HasFieldsEnclosedInQuotes=true};
        parser.SetDelimiters(sep);
        var names=parser.ReadFields()??throw new IOException("En-tête absent.");
        var rows=new List<string[]>();
        while(!parser.EndOfData)
        {
            var line=parser.LineNumber;
            var cells=parser.ReadFields();
            if(cells==null||cells.Length!=names.Length)throw new IOException($"Ligne {line} · nombre de colonnes incorrect.");
            if(cells.Any(s=>s.Length>256))throw new IOException($"Ligne {line} · valeur trop longue.");
            rows.Add(cells);
        }
        if(rows.Count==0)throw new IOException("Aucun pilote.");
        return new(names,rows,sep);
    }
    private static string Fingerprint(object item)=>Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(item)));
    private static CrewBook PrepareCsv(CrewBook book,CsvTable table,string[] map,string? link,bool refresh,List<string> notes)
    {
        var cols=map.Select((key,i)=>(key,i)).Where(x=>x.key!="").ToDictionary(x=>x.key,x=>x.i);
        if(!cols.Keys.Any(k=>k is "nom_affichage" or "nom" or "prenom" or "pseudo"))
            throw new IOException("Associez une colonne au nom du pilote.");
        var drivers=book.Drivers.ToDictionary(d=>d.Id);
        var teams=book.Teams.ToDictionary(t=>t.Id);
        var cars=(book.Cars??[]).ToDictionary(c=>c.Id);
        var previous=refresh?book.Link:null;
        var baseline=new Dictionary<Guid,string>();
        var groups=new Dictionary<Guid,List<(int Order,Guid Driver,string Role)>>();
        var definitions=new Dictionary<Guid,CsvCar>();
        var rosters=new Dictionary<Guid,List<Guid>>();
        var anonymous=new HashSet<Guid>();
        var implicitOrder=new HashSet<Guid>();
        var incoming=new Dictionary<Guid,DriverCard>();
        int line=1;
        foreach(var row in table.Rows)
        {
            line++;
            string Get(string key,string fallback="")=>cols.TryGetValue(key,out var i)?row[i].Trim():fallback;
            IOException Error(string msg)=>new($"Ligne {line} · {msg}");
            var display=Get("nom_affichage");
            if(display=="")display=(Get("prenom")+" "+Get("nom")).Trim();
            if(display=="")display=Get("pseudo");
            if(display=="")throw Error("nom absent.");
            var raw=Get("pilote_id");
            var id=CsvId("pilote",raw!=""?raw:"sans-id:"+Fingerprint(cols.OrderBy(c=>c.Key).Select(c=>new[]{c.Key,row[c.Value]})));
            drivers.TryGetValue(id,out var old);
            if(raw=="")
            {
                if(!anonymous.Add(id))throw Error("pilotes identiques sans identifiant. Précisez pilote_id.");
                var matches=drivers.Values.Where(d=>d.Id!=id&&d.Display.Equals(display,StringComparison.OrdinalIgnoreCase)).ToArray();
                if(old==null&&matches.Length>0)throw Error($"homonyme {display}. Pour reprendre une fiche, indiquez pilote_id = {string.Join(", ",matches.Select(d=>d.Id))}. Sinon indiquez un nouvel identifiant.");
                if(incoming.Values.Any(d=>d.Display.Equals(display,StringComparison.OrdinalIgnoreCase)))throw Error($"homonymes {display}. Précisez pilote_id.");
                if(refresh&&old==null)throw Error("nouveau pilote sans identifiant. Vérifiez la correspondance et renseignez pilote_id avant actualisation.");
            }
            var flag=Get("drapeau",old?.Flag??"");
            if(flag=="personnel")
            {
                if(old?.Custom==null)notes.Add(display+" · PNG absent, choisissez le drapeau dans la fiche.");
                flag=old?.Flag??"";
            }
            var d=new DriverCard(id,display,Get("prenom",old?.First??""),Get("nom",old?.Last??""),Get("pseudo",old?.Alias??""),
                Get("initiales",old?.Initials??""),Get("pays",old?.Country??""),Get("numero_favori",old?.Favorite??""),
                Get("equipe",old?.Team??""),Get("sponsor",old?.Sponsor??""),flag,old?.Custom);
            if(!d.Valid)throw Error("fiche pilote invalide.");
            if(incoming.TryGetValue(id,out var prior)&&prior!=d)throw Error("identifiant pilote contradictoire.");
            incoming[id]=d;
            Guid? team=null;
            if(Get("equipe")!="")
            {
                var tid=CsvId("équipe",Get("equipe_id")==""?Get("equipe"):Get("equipe_id"));
                team=tid;
                teams.TryGetValue(tid,out var t);
                var next=new TeamCard(tid,Get("equipe"),Get("equipe_court",t?.Short??""),t?.Primary??"#B82036",t?.Secondary??"#FFFFFF",
                    Get("sponsors_equipe",t?.Sponsors??""),Get("categorie",t?.Category??""),t?.Drivers??[],t?.Logo);
                if(!rosters.TryGetValue(tid,out var roster))rosters[tid]=roster=[];
                else if(next!=t)throw Error("équipe contradictoire.");
                roster.Add(id);
                teams[tid]=next;
            }
            var car=CsvId("voiture",Get("equipage_id")==""?"solo:"+id:Get("equipage_id"));
            if(!groups.TryGetValue(car,out var group))groups[car]=group=[];
            var role=Get("role").ToLowerInvariant();
            if(Get("ordre")==""&&role!="copilote")implicitOrder.Add(car);
            if(role is not ("" or "pilote" or "copilote"))throw Error("fonction inconnue.");
            if(!int.TryParse(Get("ordre",role=="copilote"?"2":(group.Count+1).ToString()),out int order)||order<1||
                group.Any(g=>g.Order==order||g.Driver==id))throw Error("ordre ou membre en double. Précisez equipage_id et ordre.");
            group.Add((order,id,role));
            var mode=Get("mode").ToLowerInvariant() switch{
                "solo" or "individuel"=>CrewMode.Solo,"rallye" or "rally"=>CrewMode.Rally,
                "endurance"=>CrewMode.Endurance,""=>(CrewMode)(-1),_=>throw Error("mode inconnu.")};
            var def=new CsvCar(car,Get("variante"),Get("numero_voiture"),mode,Array.Empty<Guid>(),team,Get("categorie"),Get("sponsor_voiture"));
            if(definitions.TryGetValue(car,out var first)&&first!=def)throw Error("données de voiture contradictoires.");
            definitions[car]=def;
        }
        bool Accept(Guid id,object? old,object next,string caption)
        {
            var hash=Fingerprint(next);
            var prior=previous?.Baseline.GetValueOrDefault(id);
            if(old!=null&&hash!=Fingerprint(old)&&prior!=Fingerprint(old))
            {
                notes.Add("Conflit · fiche locale conservée · "+caption);
                if(prior!=null)baseline[id]=prior;
                return false;
            }
            baseline[id]=hash;
            if(old==null||hash!=Fingerprint(old))notes.Add((old==null?"Création · ":"Modification · ")+caption);
            return true;
        }
        foreach(var (id,d) in incoming)
        {
            var old=drivers.GetValueOrDefault(id);
            if(Accept(id,old,d,"pilote "+(old!=null?old.Display+" → ":"")+d.Display))drivers[id]=d;
        }
        var originals=book.Teams.ToDictionary(t=>t.Id);
        foreach(var (id,roster) in rosters)
        {
            var old=originals.GetValueOrDefault(id);
            var t=teams[id] with{Drivers=teams[id].Drivers.Concat(roster).Distinct().ToArray()};
            teams[id]=Accept(id,old,t,"équipe "+t.Name)?t:old!;
        }
        foreach(var (id,group) in groups)
        {
            var def=definitions[id];
            var ordered=group.OrderBy(g=>g.Order).ToArray();
            var ids=ordered.Select(g=>g.Driver).ToArray();
            var mode=(int)def.Mode>=0?def.Mode:group.Any(g=>g.Role=="copilote")?CrewMode.Rally:ids.Length==1?CrewMode.Solo:CrewMode.Endurance;
            var title=def.Name!=""?def.Name:drivers[ids[0]].Display;
            if(!new CrewIdentity(mode,ids.Select(k=>drivers[k]).ToArray()).Valid||
                ordered.Where((g,i)=>g.Role!=""&&g.Role!=(mode==CrewMode.Rally&&i==1?"copilote":"pilote")).Any())
                throw new IOException(title+" · vérifiez mode, rôles et ordre.");
            var inherited=drivers[ids[0]].Sponsor;
            if(inherited==""&&def.Team is Guid tid)inherited=teams[tid].Sponsors;
            var next=def with{Name=title,Members=ids,Mode=mode,Sponsor=def.Sponsor==inherited?"":def.Sponsor};
            if(cars.TryGetValue(id,out var old))
            {
                if(mode==CrewMode.Endurance&&implicitOrder.Contains(id)&&!old.Members.SequenceEqual(ids))
                    throw new IOException(title+" · précisez ordre pour changer les membres sans ambiguïté.");
                if(old.Number!=next.Number)notes.Add(title+" · numéro "+old.Number+" → "+next.Number);
                if(!old.Members.SequenceEqual(ids))notes.Add(title+" · changement d’ordre ou de membres");
                foreach(var k in old.Members.Except(ids))notes.Add(title+" · absent "+drivers.GetValueOrDefault(k)?.Display);
            }
            if(Accept(id,old,next,"équipage "+title))cars[id]=next;
        }
        if(previous!=null)
            foreach(var id in previous.Cars.Except(groups.Keys))
                if(cars.TryGetValue(id,out var absent))
                    notes.Add("Équipage absent · conservé · "+absent.Name+" · "+string.Join(", ",absent.Members.Select(k=>drivers[k].Display)));
        return new(drivers.Values.ToArray(),teams.Values.ToArray(),cars.Values.ToArray(),
            link==null?book.Link:new(link,table.Headers,map,baseline,groups.Keys.ToArray()));
    }


    private static LiveryVariant CsvVariant(CrewBook book,CsvCar car,LiveryVariant? existing)
    {
        if(existing?.Detached==true)throw new IOException("Variante dissociée protégée.");
        var members=car.Members.Select(id=>{
            var driver=book.Drivers.First(d=>d.Id==id);
            var original=existing?.Crew?.Members.FirstOrDefault(d=>d.Id==id);
            return original?.Custom==null?driver:driver with{Custom=original.Custom,Flag=original.Flag};
        }).ToArray();
        var team=book.Teams.FirstOrDefault(t=>t.Id==car.Team);
        if(team!=null&&existing?.Crew?.Team is {} local&&local.Id==team.Id)
            team=team with{Primary=local.Primary,Secondary=local.Secondary,Logo=local.Logo??team.Logo};
        var crew=new CrewIdentity(car.Mode,members,team);
        var pilot=members[0];
        var v=existing??new LiveryVariant(car.Name,"","","","","",VariantId:car.Id);
        return v with{Name=car.Name,Driver=pilot.Display,Number=car.Number,Country=pilot.Country,Crew=crew,
            Sponsor=car.Sponsor!=""?car.Sponsor:pilot.Sponsor!=""?pilot.Sponsor:crew.Team?.Sponsors??"",Category=car.Category};
    }
    private static void WriteCsv(string path,IEnumerable<LiveryVariant> entries,bool pilots=false)
    {
        using var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write);
        using var writer=new StreamWriter(stream,new UTF8Encoding(true));
        writer.WriteLine(CsvHeader);
        foreach(var v in entries)
        {
            var crew=v.Crew??new CrewIdentity(CrewMode.Solo,[new DriverCard(CsvId("historique",v.VariantId?.ToString()??v.Name),v.Driver,Country:v.Country,Sponsor:v.Sponsor)]);
            var team=crew.Team;
            var car=v.VariantId??CsvId("variante",v.Name);
            for(int i=0;i<crew.Members.Length;i++)
            {
                var d=crew.Members[i];
                string[] cells=[d.Id.ToString(),team?.Id.ToString()??"",pilots?"":car.ToString(),team?.Name??d.Team,team?.Short??"",
                    pilots?"":v.Name,pilots?"":crew.Mode switch{CrewMode.Rally=>"rallye",CrewMode.Solo=>"individuel",_=>"endurance"},
                    v.Number,crew.Mode==CrewMode.Rally&&i==1?"copilote":"pilote",(i+1).ToString(),d.First,d.Last,d.Display,d.Alias,d.Initials,
                    d.Country,d.Favorite,d.Sponsor,v.Category,d.Custom==null?d.Flag:"personnel",team?.Sponsors??"",v.Sponsor];
                writer.WriteLine(string.Join(";",cells.Select(s=>"\""+s.Replace("\"","\"\"")+"\"")));
            }
        }
    }
}
