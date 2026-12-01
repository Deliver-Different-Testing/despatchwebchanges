/**
 * Simple Price Edit Dialog Types
 */

import type {ShowToastFn} from '../../../services/toastService';

export type PricingMode = 'recalculate' | 'base' | 'gross';

export interface PriceEditResult {
    mode: PricingMode;
    amount: number;
}

export interface ChildJobPrice {
    jobId: number;
    jobNumber: string;
    charge: number;
    isPrebook: boolean;
    isBulkJob: boolean;
}

export interface ChildPriceUpdate {
    jobId: number;
    isPrebook: boolean;
    isBulkJob: boolean;
    newPrice: number;
}

/**
 * Props for the SimplePriceEditDialog component
 */
export interface SimplePriceEditDialogProps {
    open: boolean;
    jobNumber: string;
    currentCharge: number;
    isPrebook: boolean;
    isBulk?: boolean;
    hideRecalculate?: boolean;
    childJobs?: ChildJobPrice[];
    /** When true the dialog opens in view-only mode: fields disabled, no Save. */
    readOnly?: boolean;
    onClose: () => void;
    onSubmit: (mode: PricingMode, amount: number, childUpdates: ChildPriceUpdate[], reason: string) => Promise<number>;
    showToast: ShowToastFn;
}

/**
 * Options passed when opening the dialog from AngularJS
 */
export interface SimplePriceEditDialogOptions {
    jobId: number;
    jobNumber: string;
    currentCharge: number;
    isPrebook: boolean;
    isBulk?: boolean;
    hideRecalculate?: boolean;
    readOnly?: boolean;
}
