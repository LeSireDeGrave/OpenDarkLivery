// SPDX-License-Identifier: GPL-3.0-or-later
namespace OpenDarkLivery.Candidate.Core;

public enum FileDropAction { Reject, Open, Import }
public sealed record FileDropPlan(FileDropAction Action, string Message);
