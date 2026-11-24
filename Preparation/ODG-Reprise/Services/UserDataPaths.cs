// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
namespace OpenDarkLivery.Candidate.Services;

internal static class UserDataPaths
{
    internal static string Resolve(string platform, string home, string local, string? xdg) => Path.Combine(
        platform == "windows" ? local : platform == "macos" ? Path.Combine(home, "Library", "Application Support") :
        !string.IsNullOrWhiteSpace(xdg) && Path.IsPathFullyQualified(xdg) ? xdg : Path.Combine(home, ".local", "share"), "OpenDarkLivery.Candidate");
    internal static string Default => Path.Combine(CandidatePaths.DataDirectory, "data");
}
