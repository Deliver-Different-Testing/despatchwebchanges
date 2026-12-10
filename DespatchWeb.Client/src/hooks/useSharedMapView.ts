import {useEffect, useMemo, useSyncExternalStore} from 'react';
import {
    getSharedMapSettingsState,
    loadSharedMapSettings,
    resolveSharedMapSettings,
    saveSharedMapSettings,
    subscribeSharedMapSettings,
    updateSharedMapView,
} from '../services/sharedMapSettings';
import type {CourierMapDisplaySettings, MapViewMode} from '../pages/courier-map/CourierMapDisplaySettings';

/**
 * The user's shared map settings. `view`/`traffic` are undefined until the user has saved a choice,
 * so maps without one keep their own defaults instead of all switching to the Courier Map's look.
 */
export function useSharedMapView() {
    const {loaded, saved} = useSyncExternalStore(subscribeSharedMapSettings, getSharedMapSettingsState);

    useEffect(() => {
        void loadSharedMapSettings();
    }, []);

    const settings = useMemo(() => resolveSharedMapSettings(saved), [saved]);

    return {
        loaded,
        view: saved?.mapView as MapViewMode | undefined,
        traffic: saved?.trafficEnabled,
        /** Full settings with defaults filled in, for the Courier Map's marker display settings. */
        settings,
        setView: (mapView: MapViewMode) => updateSharedMapView({mapView}),
        setTraffic: (trafficEnabled: boolean) => updateSharedMapView({trafficEnabled}),
        saveSettings: (next: CourierMapDisplaySettings) => saveSharedMapSettings(next),
    };
}
