import React from 'react';
import { Redirect, Route, useParams } from 'react-router-dom';
import NotFound from 'Components/NotFound';
import Switch from 'Components/Router/Switch';
import AccessRequestsPage from 'Portal/AccessRequests/AccessRequestsPage';
import AuditLogPage from 'Portal/Audit/AuditLogPage';
import SettingsChangesMoved from 'Portal/Audit/SettingsChangesMoved';
import { libraryPath } from 'Portal/Library/libraryText';
import LibraryTitlePage from 'Portal/Library/LibraryTitlePage';
import NotRequestedPage from 'Portal/Library/NotRequestedPage';
import AddMembersPage from 'Portal/Members/AddMembers/AddMembersPage';
import MemberDetailPage from 'Portal/Members/MemberDetailPage';
import MembersPage from 'Portal/Members/MembersPage';
import ServerUsersPage from 'Portal/Members/ServerUsers/ServerUsersPage';
import OutagesPage from 'Portal/Outages/OutagesPage';
import LibraryRepairPage from 'Portal/Problems/LibraryRepairPage';
import QueuePage from 'Portal/Queue/QueuePage';
import RequestDetailPage from 'Portal/Requests/RequestDetailPage';
import RequestsPage from 'Portal/Requests/RequestsPage';
import WhatsNewPage from 'Portal/WhatsNew/WhatsNewPage';
import DevelopmentSettingsConnector from 'Settings/Development/DevelopmentSettingsConnector';
import GeneralSettingsConnector from 'Settings/General/GeneralSettingsConnector';
import ConnectionsSettings from 'Settings/Requestarr/Connections/ConnectionsSettings';
import ImportPage from 'Settings/Requestarr/Import/ImportPage';
import RequestSettings from 'Settings/Requestarr/RequestSettings';
import SeriesFixesPage from 'Settings/SeriesFixes/SeriesFixesPage';
import Settings from 'Settings/Settings';
import UISettingsConnector from 'Settings/UI/UISettingsConnector';
import HomeRedirect from 'Setup/HomeRedirect';
import SetupPage from 'Setup/SetupPage';
import BackupsConnector from 'System/Backup/BackupsConnector';
import LogsTableConnector from 'System/Events/LogsTableConnector';
import Logs from 'System/Logs/Logs';
import Status from 'System/Status/Status';
import Tasks from 'System/Tasks/Tasks';
import getPathWithUrlBase from 'Utilities/getPathWithUrlBase';

// A page that moved or was replaced: its old address, in docs, bookmarks and Discord messages, lands where it is now,
// as Sonarr's AppRoutes sends its retired pages on with a Redirect.
function movedTo(path: string) {
  return function MovedPage() {
    return <Redirect to={getPathWithUrlBase(path)} />;
  };
}

// A library title's page, which had an address of its own before it was under Not requested.
function LibraryTitleMoved() {
  const place = useParams<{ instanceId: string; itemId: string }>();

  return <Redirect to={getPathWithUrlBase(libraryPath(place))} />;
}

const MOVED = [
  {
    from: '/settings/discord',
    component: movedTo('/settings/connections#discord'),
  },
  {
    from: '/settings/instances',
    component: movedTo('/settings/connections#media-managers'),
  },
  { from: '/settings/changes', component: SettingsChangesMoved },
  { from: '/queue', component: movedTo('/activity/queue') },
  { from: '/access-requests', component: movedTo('/activity/access-requests') },
  {
    from: '/activity/server-problems',
    component: movedTo('/requests/library-repair'),
  },
  { from: '/library/:instanceId/:itemId', component: LibraryTitleMoved },
  { from: '/audit', component: movedTo('/activity/history') },
  { from: '/outages', component: movedTo('/system/outages') },
  { from: '/system/whats-new', component: movedTo('/system/updates') },
];

function AppRoutes() {
  return (
    <Switch>
      {/*
        Home
      */}

      <Route exact={true} path="/" component={HomeRedirect} />

      {window.Requestarr.urlBase && (
        <Route
          exact={true}
          path="/"
          // eslint-disable-next-line @typescript-eslint/ban-ts-comment
          // @ts-ignore
          addUrlBase={false}
          component={HomeRedirect}
        />
      )}

      {/*
        Admin portal
      */}

      <Route exact={true} path="/requests" component={RequestsPage} />

      <Route
        exact={true}
        path="/requests/not-requested"
        component={NotRequestedPage}
      />

      <Route
        path={libraryPath({ instanceId: ':instanceId', itemId: ':itemId' })}
        component={LibraryTitlePage}
      />

      <Route path="/requests/library-repair" component={LibraryRepairPage} />

      <Route path="/requests/:id" component={RequestDetailPage} />

      <Route exact={true} path="/members" component={MembersPage} />

      <Route exact={true} path="/members/add" component={AddMembersPage} />

      <Route
        exact={true}
        path="/members/server-users"
        component={ServerUsersPage}
      />

      <Route path="/members/:id" component={MemberDetailPage} />

      {/*
        Activity
      */}

      <Route path="/activity/queue" component={QueuePage} />

      <Route path="/activity/access-requests" component={AccessRequestsPage} />

      <Route path="/activity/history" component={AuditLogPage} />

      {/*
        Settings
      */}

      <Route exact={true} path="/settings" component={Settings} />

      <Route path="/settings/general" component={GeneralSettingsConnector} />

      <Route path="/settings/ui" component={UISettingsConnector} />

      <Route path="/settings/requests" component={RequestSettings} />

      <Route path="/settings/connections" component={ConnectionsSettings} />

      <Route path="/settings/series-fixes" component={SeriesFixesPage} />

      <Route path="/settings/import" component={ImportPage} />

      <Route path="/setup" component={SetupPage} />

      <Route
        path="/settings/development"
        component={DevelopmentSettingsConnector}
      />

      {/*
        System
      */}

      <Route path="/system/status" component={Status} />

      <Route path="/system/outages" component={OutagesPage} />

      <Route path="/system/tasks" component={Tasks} />

      <Route path="/system/backup" component={BackupsConnector} />

      {/* Each version's changes, as Sonarr's Updates page lists them: Requestarr updates through its container image,
        with no release feed for Servarr's own Updates page to list. */}
      <Route path="/system/updates" component={WhatsNewPage} />

      <Route path="/system/events" component={LogsTableConnector} />

      <Route path="/system/logs/files" component={Logs} />

      {MOVED.map(({ from, component }) => (
        <Route key={from} path={from} component={component} />
      ))}

      {/*
        Not Found
      */}

      <Route path="*" component={NotFound} />
    </Switch>
  );
}

export default AppRoutes;
