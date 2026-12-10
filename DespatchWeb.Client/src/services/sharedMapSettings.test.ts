import {getPreference, savePreference} from '../api/preferencesApi';
import {
    getSharedMapSettingsState,
    loadSharedMapSettings,
    parseSharedMapSettings,
    resetSharedMapSettingsForTests,
    updateSharedMapView,
} from './sharedMapSettings';

vi.mock('../api/preferencesApi', () => ({getPreference: vi.fn(), savePreference: vi.fn()}));

describe('sharedMapSettings', () => {
    beforeEach(() => {
        resetSharedMapSettingsForTests();
        vi.mocked(getPreference).mockReset().mockResolvedValue(null);
        vi.mocked(savePreference).mockReset().mockResolvedValue(undefined);
    });

    it('drops corrupt or unknown values instead of breaking the maps', () => {
        expect(parseSharedMapSettings('not json')).toBeNull();
        expect(parseSharedMapSettings('[1]')).toBeNull();
        expect(parseSharedMapSettings(JSON.stringify({mapView: 'hybrid', trafficEnabled: 'yes', markerScale: 2})))
            .toEqual({markerScale: 2});
    });

    it('reads the preference once and treats nothing saved as loaded', async () => {
        await Promise.all([loadSharedMapSettings(), loadSharedMapSettings()]);

        expect(getPreference).toHaveBeenCalledTimes(1);
        expect(getSharedMapSettingsState()).toEqual({loaded: true, saved: null});
    });

    it('stays unloaded when the read fails so a later call retries', async () => {
        vi.spyOn(console, 'error').mockImplementation(() => {});
        vi.mocked(getPreference).mockRejectedValueOnce(new Error('offline'));
        await loadSharedMapSettings();
        expect(getSharedMapSettingsState().loaded).toBe(false);

        await loadSharedMapSettings();
        expect(getSharedMapSettingsState().loaded).toBe(true);
    });

    it('changes only the view, keeping the rest of what was saved', async () => {
        vi.mocked(getPreference).mockResolvedValue(JSON.stringify({markerScale: 2, trafficEnabled: true}));
        await loadSharedMapSettings();

        updateSharedMapView({mapView: 'terrain'});

        await vi.waitFor(() => expect(savePreference).toHaveBeenCalledTimes(1));
        expect(JSON.parse(vi.mocked(savePreference).mock.calls[0][1])).toEqual({
            markerScale: 2, trafficEnabled: true, mapView: 'terrain',
        });
    });

    it('saves only the changed field for a user with nothing saved, so other maps keep their defaults', async () => {
        updateSharedMapView({mapView: 'satellite'});

        await vi.waitFor(() => expect(savePreference).toHaveBeenCalledTimes(1));
        expect(JSON.parse(vi.mocked(savePreference).mock.calls[0][1])).toEqual({mapView: 'satellite'});
    });

    it('does not save over a preference it failed to read', async () => {
        vi.spyOn(console, 'error').mockImplementation(() => {});
        vi.mocked(getPreference).mockRejectedValue(new Error('offline'));

        updateSharedMapView({trafficEnabled: true});
        await loadSharedMapSettings();

        expect(savePreference).not.toHaveBeenCalled();
    });
});
