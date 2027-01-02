using Sandcastle.Mods.Infrastructure;

namespace Sandcastle.Mods.Desktop;

internal sealed partial class ManagerWindow
{
    private readonly UiDraftInbox inbox;
    private readonly ComboBox draftPicker = Choices();
    private readonly TextBox draftResult = Output();
    private Button? applyDraftButton;
    private (string Vault, string Build, ReviewedUiDraft Draft)? reviewedDraft;

    private void BuildDraftInboxPage()
    {
        var t = Page("In-game drafts");
        AddRow(t, Caption("Approve trusted mods for the next compatible launch, or review in-game proposals. Close Sandcastle first."));
        AddRow(t, Actions(ButtonFor("Publish game view", PublishGameView), ButtonFor("Refresh inbox", RefreshDraftInbox)));
        AddRow(t, Caption("Select a draft ID (proposals are retained; review may reject an outdated revision)."));
        AddRow(t, draftPicker);
        applyDraftButton = ButtonFor("Apply reviewed draft…", ApplyDraft);
        applyDraftButton.Enabled = false;
        AddRow(t, Actions(ButtonFor("Review draft", ReviewDraft), applyDraftButton));
        AddRow(t, Actions(ButtonFor("Approve runtime profile…", ApproveRuntimeProfile),
            ButtonFor("Disable runtime profile…", DisableRuntimeProfile)));
        AddRow(t, draftResult, fill: true);
        draftPicker.SelectedIndexChanged += (_, _) => ClearDraftReview();
        ClearDraftReview();
    }

    private void ApproveRuntimeProfile()
    {
        var path=openedVault;
        var target=build.Text.Trim();
        if(path is null || target.Length==0) { Problem("Open a vault and probe a target build first."); return; }
        Run("Reviewing runtime profile",()=>ManagedExercise.Review(path,target),review=>
        {
            draftResult.Text=$"Profile: {review.Plan.Profile} | Revision: {review.Plan.Revision}\r\n"+
                string.Join("\r\n",review.Plan.Plugins.Select(p=>$"{p.Id} {p.Version} — {p.Assembly.Sha256}"))+
                $"\r\nReview SHA-256: {review.ReviewSha256}";
            if(!Confirm("Approve the listed DLLs for execution inside the next compatible Sandcastle launch? "+
                "Mods run with your Windows permissions. Close the game first.\r\n"+
                "F9 can enable or disable these mods and adjust declared settings on future launches. "+
                "Approving again resets any in-game overrides. Back up worlds before changing mods.\r\n"+
                draftResult.Text)) return;
            // Run's previous invocation is busy until its display callback returns.
            BeginInvoke(new Action(()=>Run("Publishing approved runtime profile",
                ()=>RuntimeActivationPublisher.Publish(path,target,review.ReviewSha256),
                result=>draftResult.Text="Profile approved for next compatible launch. Restart Sandcastle.\r\n"+result)));
        });
    }

    private void DisableRuntimeProfile()
    {
        if(!Confirm("Disable the approved runtime profile for future launches? Close Sandcastle first. Mod archives and profiles are retained.")) return;
        Run("Disabling runtime profile",RuntimeActivationPublisher.Disable,
            result=>draftResult.Text="Runtime profile disabled.\r\n"+result);
    }

    private void ClearDraftReview()
    {
        reviewedDraft = null;
        if (applyDraftButton is not null) applyDraftButton.Enabled = false;
        draftResult.Text = "Review a proposal or explicitly approve the active profile. Nothing is activated by opening this tab.";
    }

    private void PublishGameView()
    {
        var path = openedVault;
        var target = build.Text.Trim();
        if (path is null || target.Length == 0) { Problem("Open a vault and enter a target build first."); return; }
        ClearDraftReview();
        Run("Publishing offline game view", () => inbox.Publish(path, target),
            result => draftResult.Text = "View published. Open F9 in a compatible game and refresh the library." +
                Environment.NewLine + result);
    }

    private void RefreshDraftInbox()
    {
        ClearDraftReview();
        Run("Reading draft inbox", inbox.List, ids =>
        {
            draftPicker.Items.Clear();
            foreach (var id in ids) draftPicker.Items.Add(id);
            if (ids.Length != 0) draftPicker.SelectedIndex = 0;
            draftResult.Text = ids.Length == 0 ? "No staged proposals." : $"{ids.Length} proposals. Select an ID to review.";
        });
    }

    private void ReviewDraft()
    {
        var path = openedVault;
        var target = build.Text.Trim();
        if (path is null || target.Length == 0 || draftPicker.SelectedItem is not string id)
        { Problem("Open a vault, enter a build and select a draft."); return; }
        ClearDraftReview();
        Run("Reviewing proposal", () => inbox.Review(path, target, id), result =>
        {
            var r = result.Review;
            draftResult.Text = $"Draft: {result.Id}\r\nSHA-256: {result.Sha256}\r\nSource revision: {r.SourceRevision}\r\n" +
                $"Operation: {r.Kind}\r\nProfile: {r.CurrentProfile} → {r.TargetProfile}\r\n" +
                $"Plan valid: {r.PlanValid}\r\n\r\nSelected packages:\r\n" +
                (r.Selected.Length == 0 ? "(None)" : string.Join("\r\n", r.Selected.Select(p => $"{p.Id} {p.Version} — {p.Hash}"))) +
                "\r\n\r\nLoad order:\r\n" + string.Join("\r\n", r.LoadOrder) +
                "\r\n\r\nValidation:\r\n" + string.Join("\r\n", r.Errors) +
                "\r\n\r\nRuntime remains disabled.";
            if (r.PlanValid)
            {
                reviewedDraft = (path, target, result);
                applyDraftButton!.Enabled = true;
            }
        }, ClearDraftReview);
    }

    private void ApplyDraft()
    {
        if (reviewedDraft is not { } reviewed || draftPicker.SelectedItem is not string id ||
            reviewed.Vault != openedVault || reviewed.Build != build.Text.Trim() || reviewed.Draft.Id != id)
        { Problem("Review the selected draft again."); return; }
        if (!Confirm($"Apply reviewed draft {id} to the offline vault?\r\n" +
            $"Profile: {reviewed.Draft.Review.TargetProfile}\r\nRevision: {reviewed.Draft.Review.SourceRevision}\r\n" +
            "Other proposals from the same revision will become stale. No game or save files are written.")) return;
        ClearDraftReview();
        Run("Applying offline proposal", () =>
        {
            var result = inbox.Apply(reviewed.Vault, reviewed.Build, id, reviewed.Draft.Sha256);
            return (Result: result, Snapshot: PackageVault.Open(reviewed.Vault).Snapshot(reviewed.Build));
        }, outcome =>
        {
            DisplayVault(outcome.Snapshot);
            draftResult.Text = $"Applied draft {id}. Revision {outcome.Result.Review.ResultRevision}.\r\n" +
                "Publish game view to make the new offline selection visible in the next preview. Runtime remains disabled.";
        }, () =>
        {
            displayedRevision = null;
            ClearDraftReview();
            draftResult.Text = "Apply or refresh failed. Refresh the offline vault before retrying; do not assume no change committed.";
        });
    }
}
