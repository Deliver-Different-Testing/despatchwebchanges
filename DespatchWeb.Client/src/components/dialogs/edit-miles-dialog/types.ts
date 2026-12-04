/**
 * Edit Miles Dialog Types
 */

import type {ShowToastFn} from '../../../services/toastService';

export type DistanceUnit = 'miles' | 'km';

export const MILES_MAX = 10000;

/** What is being corrected: a job's pricing miles, or a linked stop's billed or driver-pay miles. */
export type EditMilesVariant = 'job' | 'stopBilled' | 'stopDriverPay';

/** What the server reports after a miles change has been saved. */
export interface EditMilesResult {
    /** The miles now held, or null when reverted to the default. */
    miles: number | null;
    /** The re-rated job price (job variant only). */
    rate?: number;
    /** The price was set by hand, so the new miles did not change it (job variant only). */
    priceLocked?: boolean;
}

export interface EditMilesDialogProps {
    open: boolean;
    jobNumber: string;
    /** The miles currently in use. */
    miles: number;
    /** True when `miles` was typed in by staff rather than measured (or, for driver pay, differs from billed). */
    isManual: boolean;
    variant?: EditMilesVariant;
    /** Unit shown after the current figure; defaults to "miles". */
    unitLabel?: string;
    readOnly?: boolean;
    /** Distance unit shown to staff: miles for US tenants, km elsewhere. */
    unit?: DistanceUnit;
    onClose: () => void;
    /** `miles` is null to revert to the default. */
    onSubmit: (miles: number | null, reason: string) => void | Promise<void>;
    showToast: ShowToastFn;
}

export interface EditMilesDialogOptions {
    jobId: number;
    jobNumber: string;
    miles: number;
    isManual: boolean;
    variant?: EditMilesVariant;
    unitLabel?: string;
    readOnly?: boolean;
    unit?: DistanceUnit;
}
