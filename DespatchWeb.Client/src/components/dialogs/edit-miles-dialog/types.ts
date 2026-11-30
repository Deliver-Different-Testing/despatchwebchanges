/**
 * Edit Miles Dialog Types
 */

import type {ShowToastFn} from '../../../services/toastService';

export const MILES_REASON_MIN_LENGTH = 3;
export const MILES_REASON_MAX_LENGTH = 200;
export const MILES_MAX = 10000;

/** What the server reports after a miles change has been saved and the job re-rated. */
export interface EditMilesResult {
    /** The miles now held on the job, or null when the job was reverted to calculated miles. */
    miles: number | null;
    rate: number;
    /** The price was set by hand, so the new miles did not change it. */
    priceLocked: boolean;
}

export interface EditMilesDialogProps {
    open: boolean;
    jobNumber: string;
    /** The miles the job is currently priced on. */
    miles: number;
    /** True when `miles` was typed in by staff rather than measured. */
    isManual: boolean;
    readOnly?: boolean;
    onClose: () => void;
    /** `miles` is null to revert to the calculated route. */
    onSubmit: (miles: number | null, reason: string) => void | Promise<void>;
    showToast: ShowToastFn;
}

export interface EditMilesDialogOptions {
    jobId: number;
    jobNumber: string;
    miles: number;
    isManual: boolean;
    readOnly?: boolean;
}
