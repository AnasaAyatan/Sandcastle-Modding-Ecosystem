# Sandcastle Script Extender + Mod Manager 0.12.1

Windows x64, Steam build 27471280. This guide covers the complete review bundle; choose either this bundle or the separate Runtime, Desktop, SDK and Recovery files. Do not deploy both. This edition omits the desktop release check and remote catalog download. Import signed catalogs from disk. The separate BepInEx loader can download Unity libraries on first launch.

1. Close the game, back up your saves and temporarily disable Steam Cloud. Keep the backup outside Steam.
2. Install Microsoft's .NET 10 Desktop Runtime for Windows x64. Obtain the original BepInEx Unity IL2CPP win-x64 build 794 (+54792c7) ZIP separately. Keep that ZIP intact.
3. Remove a previous deployment with its own recovery session or Vortex purge. Keep your vault and backups. Use only one deployment method.
4. Extract this ZIP outside Steam. Open Windows PowerShell in the folder with Install.ps1. Run the following, specifying the full path of the loader ZIP.

~~~powershell
$loader = Read-Host 'Full loader ZIP path'
powershell.exe -NoProfile -File .\Install.ps1 -LoaderZip "$loader"
~~~

Keep the printed recovery session directory. On another Steam drive use -GameDirectory and -WorkParent with an existing work folder on that drive outside the game tree.

Start at the title screen. F9 opens the manager. The plugin list is empty until you import and approve trusted packages in manager\SCMM.Desktop.exe with the game closed. Approve the exact build and plugin files under In-game drafts. Plugins run with your Windows permissions. After restarting, F1 in the panel selects Next launch. Only approved plugins are eligible. F10 toggles a row, F5 discards changes, and F11 twice confirms the next launch. F2 stops plugins for this session. Disable the runtime profile on the desktop to revoke approval.

F9 then F8 displays the game phase, pause state and held item type when available. On a new beach, pick up a tool and check that the displayed type changes. Test only in a disposable new world. Basic construction was reported to work during the same-version preview test; existing-world compatibility, tool identification and comprehensive construction physics remain unverified. The desktop folder picker can reject an unintended Steam path; select an existing vault outside Steam, not a new vault in the game directory. If the game fails to start, close it and return to the extracted folder.

~~~powershell
$session = Read-Host 'Full recovery session path'
powershell.exe -NoProfile -File .\Install.ps1 -Action Recover -Session "$session"
~~~

Recovery quarantines tracked installation files. It leaves live saves in place. Restore a save backup to a separate directory for inspection first.
