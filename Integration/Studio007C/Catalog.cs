// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Linq;
using OpenDarkLivery.Candidate.Services;
namespace OpenDarkLivery.Candidate;
public partial class MainWindow
{
    private static string? StudioKey(WorkshopVehicle v)=>v.Game!="ac"?null:v.Id.ToLowerInvariant() switch {
        "snp_zhonghua_zidantou_wangan_spec"=>"zhonghua",
        "odl_007c_formula_k" or "formula_k"=>"formula",_=>null};
    private static CatalogSnapshot StudioCatalog(CatalogSnapshot s)
    {
        if(s.Game!="ac")return s;
        var ids=s.Classes.SelectMany(c=>c.Cars).Select(c=>c.NativeId??c.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var cars=new[]{
            new CatalogCar("snp_zhonghua_zidantou_wangan_spec","Zhonghua Zidantou","Zhonghua","Zidantou",1994,null,null,null,"Profil local","snp_zhonghua_zidantou_wangan_spec"),
            new CatalogCar("odl_007c_formula_k","Formula K","Kunos","Formula K",null,null,null,null,"SDK local","odl_007c_formula_k")
        }.Where(c=>!ids.Contains(c.Id) && !(c.Model=="Formula K"&&ids.Contains("formula_k"))).ToArray();
        if(cars.Length==0)return s;
        return s with { Classes=[..s.Classes,new CatalogClass("odl-local","Modèles locaux",s.Classes.FirstOrDefault()?.Family,"Profil local",cars)]};
    }
}
