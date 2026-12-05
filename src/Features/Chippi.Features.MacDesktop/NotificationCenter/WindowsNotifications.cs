// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Chippi.Features.MacDesktop.NotificationCenter;

/// <summary>
/// Windows' own notifications through <see cref="UserNotificationListener"/>, unpackaged, as the spike read them (Sandbox, 2026-12-03 and
/// -04: allowed without a package, removal confirmed, a read in 7.1 ms). NotificationChanged fails unpackaged, so the model polls. Only the
/// real app reads it; tests and dev runs use a fake.
/// </summary>
public sealed class WindowsNotifications : INotificationSource
{
    private readonly UserNotificationListener _listener = UserNotificationListener.Current;

    public async Task<NcAccess> AccessAsync()
    {
        var status = _listener.GetAccessStatus();
        if (status == UserNotificationListenerAccessStatus.Unspecified)
            status = await _listener.RequestAccessAsync();
        return status switch
        {
            UserNotificationListenerAccessStatus.Allowed => NcAccess.Allowed,
            UserNotificationListenerAccessStatus.Denied => NcAccess.Denied,
            _ => NcAccess.Unavailable,
        };
    }

    public async Task<IReadOnlyList<Note>> ReadAsync(CancellationToken token)
    {
        var read = await _listener.GetNotificationsAsync(NotificationKinds.Toast);
        token.ThrowIfCancellationRequested();
        var notes = new List<Note>(read.Count);
        // By count and index: WinRT views' optional iterable query has failed elsewhere (AGENTS.md, App updates).
        for (int i = 0; i < read.Count; i++)
        {
            var item = read[i];
            string appId, appName;
            try
            {
                appId = item.AppInfo?.AppUserModelId ?? item.AppInfo?.Id ?? "";
                appName = item.AppInfo?.DisplayInfo?.DisplayName ?? appId;
            }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
            {
                appId = appName = "";
            }
            var texts = new List<string>();
            var binding = item.Notification?.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric);
            if (binding is not null)
            {
                var elements = binding.GetTextElements();
                for (int t = 0; t < elements.Count; t++)
                    texts.Add(elements[t].Text ?? "");
            }
            var (title, body) = NcRules.Lines(texts);
            notes.Add(new Note(item.Id, appId, appName.Length > 0 ? appName : "Notification", item.CreationTime, title, body));
        }
        return notes;
    }

    public bool Remove(uint id)
    {
        _listener.RemoveNotification(id);
        return true;
    }
}
