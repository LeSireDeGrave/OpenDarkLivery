// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml.Linq;

namespace OpenDarkLivery.Candidate.Core;

/// <summary>Reports observable losses at the existing helper/SVG boundary; never decodes CDR geometry.</summary>
internal static class CdrSvgDiagnostics
{
    internal static IReadOnlyList<string> Inspect(XElement root, CancellationToken token = default)
    {
        var warnings = new HashSet<string>
        {
            "Couleurs importées en RGB : l’identité CMYK, les tons directs et les profils colorimétriques source ne sont pas conservés."
        };
        var elements = 0;
        foreach (var element in root.DescendantsAndSelf())
        {
            token.ThrowIfCancellationRequested();
            if (++elements > Persistence.ProjectPersistenceLimits.MaxTotalNodes)
                throw ImportDiagnostics.Exception(new(ImportDiagnosticKind.Limit, "Sortie SVG CDR trop complexe pour le document ODG."));
            var name = element.Name.LocalName;
            if (name is "clipPath" or "mask" or "filter" or "use")
                warnings.Add($"CDR : {name} n’est pas restitué par le mapping SVG ; la géométrie visible peut différer de l’original.");
            foreach (var attribute in new[] { "clip-path", "mask", "filter" })
                if (Property(element, attribute) is { Length: > 0 } value && value != "none")
                    warnings.Add($"CDR : {attribute} n’est pas appliqué ; le contenu peut déborder ou perdre son effet.");
            if (name is "pattern" or "meshgradient" or "meshGradient")
                warnings.Add($"CDR : remplissage {name} non pris en charge ; fidélité du remplissage non garantie.");
            if (name == "text" && element.Descendants().Any(e => e.Name.LocalName is not "tspan"))
                throw new CdrImportException("Texte CDR avancé non représentable (notamment texte sur chemin). Aucun contenu n’a été ajouté.", kind: ImportDiagnosticKind.Unsupported);
            if (name == "g" && Property(element, "opacity") is { Length: > 0 } opacity && opacity != "1")
                warnings.Add("CDR : la transparence composée du groupe SVG n’est pas conservée exactement.");
            if (element.Attribute("transform") != null && InheritedProperty(element, "stroke") is { Length: > 0 } stroke && stroke != "none")
                // Stroke widths are scalar in the existing SVG mapping. Do not promise anisotropic stroke fidelity.
                warnings.Add("CDR : contour sous transformation SVG ; une affine non uniforme peut modifier l’épaisseur apparente du trait.");
            if (name == "text" && element.Descendants().Any(e => e.Attribute("x") != null || e.Attribute("y") != null))
                warnings.Add("CDR : texte repositionné conservé en fragments ODG ; reflow et justification CorelDRAW non conservés.");
            if (name == "text" && element.Descendants().Where(e => e.Name.LocalName == "tspan")
                .Select(e => string.Join("|", new[] { "font-family", "font-size", "font-weight", "font-style", "fill" }
                    .Select(p => InheritedProperty(e, p)))).Distinct().Skip(1).Any())
                warnings.Add("CDR : styles de texte mixtes conservés en fragments ; kerning et ancrage global non garantis.");
        }
        return warnings.Order(StringComparer.Ordinal).ToArray();
    }

    private static string Property(XElement element, string name) =>
        (element.Attribute("style")?.Value ?? "").Split(';').Select(p => p.Split(':', 2))
            .LastOrDefault(p => p.Length == 2 && p[0].Trim() == name)?[1].Trim() ?? element.Attribute(name)?.Value ?? "";

    private static string InheritedProperty(XElement element, string name) =>
        element.AncestorsAndSelf().Select(e => Property(e, name)).FirstOrDefault(value => value.Length > 0) ?? "";

    internal static IEnumerable<string> HelperWarnings(string stderr)
    {
        var count = 0;
        foreach (var line in stderr.Split('\n'))
        {
            var clean = Regex.Replace(line.Trim(), @"[\p{Cc}]+", " ");
            if (!Regex.IsMatch(clean, @"\b(warning|unsupported|not supported|ignored|loss|limitation|failed|dropped|skipped|cannot)\b", RegexOptions.IgnoreCase)) continue;
            if (++count > 32) { yield return "Lecteur CDR : d’autres avertissements ont été signalés ; rapport abrégé."; yield break; }
            yield return "Lecteur CDR : " + (clean.Length > 1024 ? clean[..1024] + "…" : clean);
        }
    }
}
