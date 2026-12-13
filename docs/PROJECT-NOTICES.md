# GMPDT project notices

**Help → Project Notices** lets people check for official messages even when
the update checker cannot offer a build. Automatic checks show a non-modal
button in the status bar; they can be turned off in the Project Notices
dialog. Dismissing a notice hides the reminder, not the notice itself.

After a notice-capable build ships, publish a message by updating
[the public feed](../.github/project-notice.json) on main. This requires
normal repository write access, not a separate web service, and does not
require an app release. Do not post private or personal information.

Example (replace the dates and message before publishing):

~~~json
{
  "schema": 1,
  "notice": {
    "id": "update-help-01",
    "title": "Trouble checking for updates?",
    "message": "Open the downloads page to install the current build manually.",
    "startsUtc": "2026-12-13T08:00:00Z",
    "expiresUtc": "2026-12-20T08:00:00Z",
    "minVersion": "2.1.4",
    "beforeVersion": "2.2.0",
    "platform": "windows",
    "showDownloads": true
  }
}
~~~

Use a new lowercase ID for a new notice. Times are UTC; the maximum notice
lifetime is 90 days. A version range, an exact full 40-character commit and
platform (windows or linux) are optional and all must match if supplied.
Set the notice to null to clear it. A notice appears on the next startup or
manual refresh, subject to GitHub caching, not as a live push. Use short plain
text; the downloads button can only open the official GitHub release page
and never downloads or installs anything by itself. Clients fetch the same
small file without accounts, cookies, device IDs or audience data.

Versions shipped before this feature cannot receive these notices.