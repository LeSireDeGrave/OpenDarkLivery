// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 LeSireDeGrave (Pinel S.)
// Extracted/adapted for OpenDarkLivery, 2026-11-19. See Docs/ODL-PROVENANCE.json.
using System;
using System.Text.Json.Serialization;
namespace OpenDarkLivery.Core;

public readonly record struct DocumentAffine(double A, double B, double C, double D, double E, double F)
{
    public static DocumentAffine Identity => new(1, 0, 0, 1, 0, 0);
    [JsonIgnore]
    public bool IsIdentity => this == Identity;
    [JsonIgnore]
    public double Determinant => A * D - B * C;
    public Point Apply(Point p) => new(A * p.X + C * p.Y + E, B * p.X + D * p.Y + F);
    public static DocumentAffine Translation(double x, double y) => new(1, 0, 0, 1, x, y);
    public static DocumentAffine Scale(double x, double y) => new(x, 0, 0, y, 0, 0);
    public static DocumentAffine ShearX(double factor) => new(1, 0, factor, 1, 0, 0);
    public static DocumentAffine ShearY(double factor) => new(1, factor, 0, 1, 0, 0);
    public static DocumentAffine Rotation(double degrees)
    {
        var r = degrees * Math.PI / 180; return new(Math.Cos(r), Math.Sin(r), -Math.Sin(r), Math.Cos(r), 0, 0);
    }
    public static DocumentAffine Around(Point p, DocumentAffine m) => Translation(p.X, p.Y) * m * Translation(-p.X, -p.Y);
    public static DocumentAffine operator *(DocumentAffine l, DocumentAffine r) => new(
        l.A*r.A+l.C*r.B, l.B*r.A+l.D*r.B, l.A*r.C+l.C*r.D, l.B*r.C+l.D*r.D,
        l.A*r.E+l.C*r.F+l.E, l.B*r.E+l.D*r.F+l.F);
    public bool TryInverse(out DocumentAffine inverse)
    {
        inverse = Identity;
        var max = Math.Max(Math.Max(Math.Abs(A), Math.Abs(B)), Math.Max(Math.Abs(C), Math.Abs(D)));
        var det = Determinant;
        if (!double.IsFinite(max + E + F + det) || max < 1e-9 || max > 1e9 || Math.Abs(det) <= 1e-12 * max * max) return false;
        inverse = new(D/det, -B/det, -C/det, A/det, (C*F-D*E)/det, (B*E-A*F)/det);
        return double.IsFinite(inverse.A+inverse.B+inverse.C+inverse.D+inverse.E+inverse.F);
    }
    public DocumentAffine Inverse() => TryInverse(out var result) ? result : throw new ArgumentException("Transformation affine singulière ou mal conditionnée.");
    public void Validate()
    {
        _ = Inverse();
        if(Math.Abs(E)>1e9 || Math.Abs(F)>1e9)throw new ArgumentException("Translation affine hors limites numériques.");
    }
    // Largest singular value, used to conservatively transport pointer tolerance.
    [JsonIgnore]
    public double MaxScale
    {
        get { var s=A*A+B*B+C*C+D*D; return Math.Sqrt((s+Math.Sqrt(Math.Max(0,s*s-4*Determinant*Determinant)))/2); }
    }
}
