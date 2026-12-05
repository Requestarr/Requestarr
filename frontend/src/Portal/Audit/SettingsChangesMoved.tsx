import { useEffect } from 'react';
import { useDispatch } from 'react-redux';
import { useHistory } from 'react-router-dom';
import { ListActions } from 'Portal/Components/PortalList';
import { listActions, SETTINGS_CHANGES } from 'Store/Actions/portalListActions';
import getPathWithUrlBase from 'Utilities/getPathWithUrlBase';

// Settings, then Changes is now History's Settings changes filter: its old address, in docs and bookmarks, opens
// History with that filter picked. The pick comes first, so History reads its first page with it.
function SettingsChangesMoved() {
  const dispatch = useDispatch();
  const history = useHistory();

  useEffect(() => {
    const { setFilter } = listActions.audit as unknown as ListActions;
    dispatch(setFilter({ selectedFilterKey: SETTINGS_CHANGES }));
    history.replace(getPathWithUrlBase('/activity/history'));
  }, [dispatch, history]);

  return null;
}

export default SettingsChangesMoved;
