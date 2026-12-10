// SPDX-License-Identifier: GPL-3.0-or-later
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using OpenDarkLivery.Candidate.Services;

namespace OpenDarkLivery.Candidate;

public partial class MainWindow
{
    private async Task<WorkshopAsset?> FindSketchfab(Window owner)
    {
        var dialog = LiveryDialog("Model Finder · fourni par Sketchfab", out var body);
        dialog.Width = 750;
        var query = LiveryField(body, "Véhicule téléchargeable", "");
        var cars = new CheckBox { Content = "Catégorie voitures et véhicules", IsChecked = true };
        var choices = new ListBox { MinHeight = 160, MaxHeight = 320 };
        var detail = LiveryLabel("");
        var status = LiveryLabel("");
        var access = LiveryField(body, "Jeton OAuth utilisateur ou adresse de retour de la connexion", "");
        access.PasswordChar = '●';
        access.MaxLength = 0;
        var approved = new CheckBox { Content = "J’ai lu la licence et je peux adapter ce modèle." };
        var results = Array.Empty<SketchfabModel>();
        SketchfabModel? verified = null;
        string? bearer = null;
        Uri? nextPage = null;
        string? state = null;
        Uri.TryCreate(Environment.GetEnvironmentVariable("ODL_SKETCHFAB_REDIRECT_URI"), UriKind.Absolute, out var callback);
        var client = Environment.GetEnvironmentVariable("ODL_SKETCHFAB_CLIENT_ID");
        using var cancel = new CancellationTokenSource();
        dialog.Closed += (_, _) => cancel.Cancel();
        var busy = false;
        var offline = false;
        var more = new Button { Content = "Résultats suivants", IsEnabled = false };
        var download = new Button { Content = "Télécharger et importer", IsEnabled = false };
        var review = new Button { Content = "Vérifier la fiche", IsEnabled = false };

        body.Children.Add(LiveryRow(LiveryButton("Rechercher", async () => await Search(null)), more,
            LiveryButton("Modèles mémorisés", () =>
            {
                if (busy) return;
                nextPage = null;
                offline = true;
                var filter = query.Text?.Trim() ?? "";
                Show(SketchfabModelFinder.Saved().Where(item => item.Name.Contains(filter,StringComparison.OrdinalIgnoreCase)
                    || item.Author.Contains(filter,StringComparison.OrdinalIgnoreCase)).OrderBy(item => item.Name).ToArray());
            })));
        body.Children.Add(cars);
        body.Children.Add(choices);
        body.Children.Add(review);
        body.Children.Add(detail);
        var login = LiveryButton("Se connecter sur Sketchfab", async () => await Run(async () =>
        {
            if (string.IsNullOrWhiteSpace(client) || callback == null || !SketchfabOAuth.IsCallback(callback))
            {
                status.Text = "L’ouverture de la connexion nécessite un client et une redirection enregistrés auprès de Sketchfab.";
                return;
            }
            state = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
            var authorization = new Uri("https://sketchfab.com/oauth2/authorize/?response_type=token&client_id="
                + Uri.EscapeDataString(client) + "&redirect_uri=" + Uri.EscapeDataString(callback.AbsoluteUri) + "&state=" + state);
            if (!SketchfabOAuth.IsLoopback(callback))
            {
                if (!await dialog.Launcher.LaunchUriAsync(authorization)) throw new IOException("Le navigateur n’a pas pu être ouvert.");
                status.Text = "Collez l’adresse de retour dans le champ de connexion.";
                return;
            }
            using var listener = SketchfabOAuth.Listen(callback);
            if (!await dialog.Launcher.LaunchUriAsync(authorization)) throw new IOException("Le navigateur n’a pas pu être ouvert.");
            status.Text = "Terminez la connexion Sketchfab dans votre navigateur.";
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancel.Token);
            deadline.CancelAfter(TimeSpan.FromMinutes(5));
            await Verify(await SketchfabOAuth.Receive(listener, callback, state, deadline.Token));
        }));
        login.IsEnabled = !string.IsNullOrWhiteSpace(client) && SketchfabOAuth.IsCallback(callback);
        body.Children.Add(LiveryRow(login, LiveryButton("Vérifier la connexion", async () => await Run(async () =>
        {
            var typed = (access.Text ?? "").Trim();
            if (Uri.TryCreate(typed, UriKind.Absolute, out var returned) && returned.Scheme is "http" or "https")
            {
                if (callback == null || state == null)
                    throw new InvalidDataException("La redirection OAuth ne correspond pas à cette connexion.");
                typed = SketchfabOAuth.Parse(callback, state, returned);
            }
            await Verify(typed);
        }))));
        body.Children.Add(approved);
        body.Children.Add(LiveryRow(download, LiveryButton("Fermer", () => dialog.Close())));
        body.Children.Add(status);

        async Task Verify(string typed)
        {
            state = null;
            bearer = null;
            var username = await SketchfabModelFinder.Authenticate(typed, cancel.Token);
            bearer = typed;
            access.Text = "";
            status.Text = "Compte Sketchfab connecté · " + username;
        }

        choices.SelectionChanged += (_, _) =>
        {
            verified = null;
            approved.IsChecked = false;
            detail.Text = (choices.SelectedItem as SketchfabModel)?.ToString() ?? "";
            Update();
        };
        approved.IsCheckedChanged += (_, _) => Update();
        more.Click += async (_, _) => { if (nextPage is { } next) await Search(next); };
        review.Click += async (_, _) => await Run(async () =>
        {
            if (choices.SelectedItem is not SketchfabModel selected) return;
            var locallyAvailable = selected.LicenceUrl != null && SketchfabModelFinder.Restore(selected) != null;
            if (offline && !locallyAvailable) throw new InvalidDataException("Le modèle mémorisé est absent ou son empreinte a changé.");
            verified = locallyAvailable ? selected : await SketchfabModelFinder.Describe(selected, cancel.Token);
            detail.Text = verified.Credit;
        });
        download.Click += async (_, _) => await Run(async () =>
        {
            if (verified == null || approved.IsChecked != true) return;
            var asset = await Task.Run(() => SketchfabModelFinder.Restore(verified), cancel.Token);
            if (asset == null)
            {
                if (offline) throw new InvalidDataException("Le modèle mémorisé est indisponible sur ce poste.");
                if (bearer == null) throw new InvalidDataException("Connectez votre compte Sketchfab pour télécharger.");
                asset = await SketchfabModelFinder.Download(verified, bearer, cancel.Token);
            }
            if (!cancel.IsCancellationRequested) dialog.Close(asset);
        });
        return await dialog.ShowDialog<WorkshopAsset?>(owner);

        async Task Search(Uri? next) => await Run(async () =>
        {
            if (string.IsNullOrWhiteSpace(query.Text)) throw new InvalidDataException("Indiquez le modèle ou le type de véhicule recherché.");
            var page = await SketchfabModelFinder.Search(query.Text.Trim(), next, cancel.Token, cars.IsChecked == true);
            offline = false;
            nextPage = page.Next;
            Show(next == null ? page.Models : results.Concat(page.Models).DistinctBy(m => m.Id).ToArray());
        });

        void Show(SketchfabModel[] matches)
        {
            results = matches;
            choices.ItemsSource = results;
            choices.SelectedIndex = results.Length == 0 ? -1 : 0;
            status.Text = results.Length == 0 ? "Aucun modèle correspondant." : "";
            Update();
        }

        void Update()
        {
            choices.IsEnabled = !busy;
            download.Content = offline ? "Importer la copie hors connexion" : "Télécharger et importer";
            more.IsEnabled = !busy && nextPage != null;
            review.IsEnabled = !busy && choices.SelectedItem != null;
            approved.IsEnabled = !busy && verified != null;
            download.IsEnabled = !busy && verified != null && approved.IsChecked == true;
        }

        async Task Run(Func<Task> work)
        {
            if (busy) return;
            busy = true;
            Update();
            status.Text = "Communication avec Sketchfab…";
            try { await work(); if (status.Text == "Communication avec Sketchfab…") status.Text = ""; }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
            catch (Exception ex) { status.Text = ex.GetBaseException().Message; }
            finally { busy = false; Update(); }
        }
    }
}
