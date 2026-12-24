import type {MockedFunction} from 'vitest';
import {
    isJobChainPictureEnabled,
    loadJobChainPictureSettingFromServer,
    setJobChainPictureEnabled,
} from './jobChainPictureSettings';
import {getPreference, savePreference} from '../api/preferencesApi';

vi.mock('../api/preferencesApi', () => ({
    getPreference: vi.fn(),
    savePreference: vi.fn(),
}));

const mockGetPreference = getPreference as MockedFunction<typeof getPreference>;
const mockSavePreference = savePreference as MockedFunction<typeof savePreference>;

describe('jobChainPictureSettings', () => {
    beforeEach(() => {
        localStorage.clear();
        vi.clearAllMocks();
        mockSavePreference.mockResolvedValue(undefined);
    });

    it('is off until the user turns it on', () => {
        expect(isJobChainPictureEnabled()).toBe(false);
    });

    it('persists locally and syncs the value to the server', () => {
        setJobChainPictureEnabled(true);

        expect(isJobChainPictureEnabled()).toBe(true);
        expect(mockSavePreference).toHaveBeenCalledWith('JobChainPicture', 'true');
    });

    it('applies the server value when one exists', async () => {
        mockGetPreference.mockResolvedValue('true');

        await loadJobChainPictureSettingFromServer();

        expect(isJobChainPictureEnabled()).toBe(true);
        expect(mockSavePreference).not.toHaveBeenCalled();
    });

    it('does not save the default when neither side has a choice', async () => {
        mockGetPreference.mockResolvedValue(null);

        await loadJobChainPictureSettingFromServer();

        expect(isJobChainPictureEnabled()).toBe(false);
        expect(mockSavePreference).not.toHaveBeenCalled();
    });

    it('seeds the server from a choice made in this browser', async () => {
        setJobChainPictureEnabled(true);
        mockSavePreference.mockClear();
        mockGetPreference.mockResolvedValue(null);

        await loadJobChainPictureSettingFromServer();

        expect(mockSavePreference).toHaveBeenCalledWith('JobChainPicture', 'true');
    });

    it('keeps a choice made while the server value was loading', async () => {
        let resolve!: (v: string | null) => void;
        mockGetPreference.mockReturnValue(new Promise(r => { resolve = r; }));

        const loading = loadJobChainPictureSettingFromServer();
        setJobChainPictureEnabled(true);
        resolve('false');
        await loading;

        expect(isJobChainPictureEnabled()).toBe(true);
    });
});
