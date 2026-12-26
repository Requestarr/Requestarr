import { useSelector } from 'react-redux';
import AppState from 'App/State/AppState';

// The connected media server's name (Plex), as the Members menu names it; undefined while none is connected.
function useMediaServer(): string | undefined {
  return useSelector(
    (state: AppState) =>
      state.settings.mediaServers.items.find((server) => server.enable)
        ?.implementation
  );
}

export default useMediaServer;
