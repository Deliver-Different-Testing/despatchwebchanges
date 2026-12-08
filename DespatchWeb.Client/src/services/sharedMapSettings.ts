/**
 * The user's map settings, shared by every map in the app.
 *
 * Backed by the `CourierMapDisplaySettings` StaffPreference, so a base view / traffic choice made on
 * any map follows the person to the others (and across devices). A single module-level copy keeps
 * the maps live-in-sync within a document and means the preference is fetched once.
 */

import {getPreference, savePreference} from '../api/preferencesApi';
import {StaffPreferenceKey} from '../types/enums/staff-preference-key.enum';
import {
    LIVE_TEMPLATE,
    type CourierMapDisplaySettings,
    type MapViewMode,
} from '../pages/courier-map/CourierMapDisplaySettings';

const MAP_VIEWS: ReadonlyArray<MapViewMode> = ['roadmap', 'satellite', 'terrain'];

export interface SharedMapSettingsState {
    /** True once the saved preference has been read (or confirmed absent). */
    loaded: boolean;
    /** What the user has saved; null until they have saved something. */
    saved: Partial<CourierMapDisplaySettings> | null;
}

let state: SharedMapSettingsState = {loaded: false, saved: null};
let loading: Promise<void> | null = null;
let saveChain: Promise<void> = Promise.resolve();
const listeners = new Set<() => void>();

function setState(next: SharedMapSettingsState): void {
    state = next;
    listeners.forEach((listener) => listener());
}

/** Parses the stored JSON, dropping anything that isn't a usable settings object or a known view. */
export function parseSharedMapSettings(raw: string | null): Partial<CourierMapDisplaySettings> | null {
    if (!raw) return null;
    try {
        const parsed: unknown = JSON.parse(raw);
        if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) return null;
        const settings = {...(parsed as Partial<CourierMapDisplaySettings>)};
        if (settings.mapView !== undefined && !MAP_VIEWS.includes(settings.mapView)) delete settings.mapView;
        if (settings.trafficEnabled !== undefined && typeof settings.trafficEnabled !== 'boolean') delete settings.trafficEnabled;
        return settings;
    } catch {
        return null;
    }
}

export function getSharedMapSettingsState(): SharedMapSettingsState {
    return state;
}

export function subscribeSharedMapSettings(listener: () => void): () => void {
    listeners.add(listener);
    return () => listeners.delete(listener);
}

/** Reads the preference once; a failed read stays unloaded so maps keep their own defaults and a later call retries. */
export function loadSharedMapSettings(): Promise<void> {
    if (state.loaded) return Promise.resolve();
    loading ??= getPreference(StaffPreferenceKey.CourierMapDisplaySettings)
        .then((raw) => { if (!state.loaded) setState({loaded: true, saved: parseSharedMapSettings(raw)}); })
        .catch((err) => console.error('[sharedMapSettings] failed to load map settings preference:', err))
        .finally(() => { loading = null; });
    return loading;
}

/** The settings with the defaults filled in, as the Courier Map shows them. */
export function resolveSharedMapSettings(saved: Partial<CourierMapDisplaySettings> | null): CourierMapDisplaySettings {
    return {...LIVE_TEMPLATE, ...saved};
}

/** Replaces the shared settings and persists them; saves are queued so they land in click order. */
export function saveSharedMapSettings(next: CourierMapDisplaySettings): void {
    setState({loaded: true, saved: next});
    saveChain = saveChain
        .then(() => savePreference(StaffPreferenceKey.CourierMapDisplaySettings, JSON.stringify(next)))
        .catch((err) => console.error('[sharedMapSettings] failed to save map settings preference:', err));
}

/** Changes only the base view / traffic, keeping the marker settings the Courier Map owns. */
export function updateSharedMapView(change: Partial<Pick<CourierMapDisplaySettings, 'mapView' | 'trafficEnabled'>>): void {
    void loadSharedMapSettings().then(() => {
        // Never save over a preference we couldn't read: it would drop the user's other saved settings.
        if (!state.loaded) return;
        saveSharedMapSettings({...state.saved, ...change} as CourierMapDisplaySettings);
    });
}

export function resetSharedMapSettingsForTests(): void {
    state = {loaded: false, saved: null};
    loading = null;
    saveChain = Promise.resolve();
    listeners.clear();
}
