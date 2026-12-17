import {getContactId} from '../api/session';
import {getPreference, savePreference} from '../api/preferencesApi';
import {StaffPreferenceKey} from '../types/enums/staff-preference-key.enum';

const storageKey = () => `showJobChainPicture_${getContactId()}`;

/** Whether Job Details shows the job chain picture. Defaults to false: users opt in via Settings. */
export function isJobChainPictureEnabled(): boolean {
    try {
        return localStorage.getItem(storageKey()) === 'true';
    } catch {
        return false;
    }
}

function persistToServer(): void {
    void savePreference(StaffPreferenceKey.JobChainPicture, String(isJobChainPictureEnabled())).catch(error =>
        console.error('Failed to sync job chain picture setting to server:', error),
    );
}

export function setJobChainPictureEnabled(enabled: boolean): void {
    localStorage.setItem(storageKey(), String(enabled));
    persistToServer();
}

/** Pulls the server value into localStorage; seeds the server only from a choice made in this browser. */
export async function loadJobChainPictureSettingFromServer(): Promise<void> {
    const before = localStorage.getItem(storageKey());
    const value = await getPreference(StaffPreferenceKey.JobChainPicture);
    if (localStorage.getItem(storageKey()) !== before) return;
    if (value === null) {
        if (localStorage.getItem(storageKey()) !== null) persistToServer();
        return;
    }
    localStorage.setItem(storageKey(), value === 'true' ? 'true' : 'false');
}
