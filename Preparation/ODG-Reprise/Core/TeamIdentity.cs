// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace OpenDarkLivery.Candidate.Core;

internal enum CrewMode { Solo, Rally, Endurance }
internal sealed record DriverCard(Guid Id,string Display,string First="",string Last="",string Alias="",
    string Initials="",string Country="",string Favorite="",string Team="",string Sponsor="",
    string Flag="",byte[]? Custom=null)
{
    internal bool Valid=>Id!=Guid.Empty&&!string.IsNullOrWhiteSpace(Display)&&
        new[]{Display,First,Last,Alias,Initials,Country,Favorite,Team,Sponsor,Flag}.All(s=>s is {Length:<=256})
        && Custom is null or {Length:>0 and <=1048576};
}
internal sealed record TeamCard(Guid Id,string Name,string Short,string Primary,string Secondary,
    string Sponsors,string Category,Guid[] Drivers,byte[]? Logo=null)
{
    internal bool Valid=>Id!=Guid.Empty&&!string.IsNullOrWhiteSpace(Name)&&Drivers!=null&&
        new[]{Name,Short,Sponsors,Category}.All(s=>s is {Length:<=256})&&
        VectorColor.TryParse(Primary,out _) && VectorColor.TryParse(Secondary,out _) &&
        Logo is null or {Length:>0 and <=1048576};
}
internal sealed record CrewIdentity(CrewMode Mode,DriverCard[] Members,TeamCard? Team=null)
{
    internal bool Valid=>Enum.IsDefined(Mode)&&Members is {Length:>0}&&Members.All(m=>m!=null&&m.Valid)
        && (Mode==CrewMode.Endurance||Members.Length==(Mode==CrewMode.Rally?2:1))&&Team?.Valid!=false;
    internal static CrewIdentity From(LiveryVariant v)=>v.Crew??new(CrewMode.Solo,
        [new(Guid.NewGuid(),v.Driver,Country:v.Country,Sponsor:v.Sponsor)]);
    internal static readonly Regex Token=new(@"\{(pilote|prenom|nom|pseudo|initiales|pays|copilote|copilote_pays|numero|equipe_court|equipe|sponsor|categorie)(?:_([1-9][0-9]*))?\}",RegexOptions.CultureInvariant);
    internal static string Resolve(LiveryVariant v,Match match)
    {
        var key=match.Groups[1].Value;
        int n=key.StartsWith("copilote",StringComparison.Ordinal)?2:1;
        if(match.Groups[2].Success&&!int.TryParse(match.Groups[2].Value,out n))return "";
        var m=v.Crew?.Members.ElementAtOrDefault(n-1);
        return key switch
        {
            "pilote" or "copilote"=>n==1?v.Driver:m?.Display??"",
            "pays" or "copilote_pays"=>n==1?v.Country:m?.Country??"",
            "prenom"=>m?.First??"", "nom"=>m?.Last??"", "pseudo"=>m?.Alias??"", "initiales"=>m?.Initials??"",
            "numero"=>v.Number,"categorie"=>v.Category,"sponsor"=>n==1?v.Sponsor:m?.Sponsor??"",
            "equipe"=>v.Crew?.Team?.Name??v.Crew?.Members[0].Team??"",
            "equipe_court"=>v.Crew?.Team?.Short??"",_=>""
        };
    }
    internal static string Expand(string text,LiveryVariant v)=>Token.Replace(text,m=>Resolve(v,m));
}
