import type {IAddressViewModel} from '../JobDetails.types';
import {JobProperty} from '../../../../types/enums/job-property.enum';
import type {DateCascadeFamilyMember} from '../../../../api/jobDetailApi';

export interface TextDialogState {
    open: boolean;
    title: string;
    label: string;
    initialValue: string;
    field: string;
    okLabel?: string;
    allowClear?: boolean;
    onSubmitExtra?: () => void;
}

/**
 * Partner-job gate. Maps a JobProperty / field key the user is editing locally
 * to the JobChangeField string used by the inter-tenant change-request
 * workflow, plus a serialiser that converts the dialog's chosen value into
 * the string payload the change-request dialog can pre-populate from.
 *
 * When a partner job is detected, the affected save path forwards the
 * captured value to `onRequestPartnerChange` instead of calling `updateField`
 * (or `updateAddress`), so the change is only ever persisted when the
 * counterparty approves the change request — never speculatively on the
 * caller side. Address and datetime fields need extra context (timezone /
 * structured payload), so they handle their own routing inline rather than
 * going through this map.
 */
export const PARTNER_GATE_SIMPLE: Record<string, {
    changeRequestField: string;
    serialise: (value: unknown) => string;
}> = {
    [JobProperty.Amount]: {changeRequestField: 'PartnerAgreedRate', serialise: v => String(v ?? '').trim()},
    [JobProperty.SpeedID]: {changeRequestField: 'Speed', serialise: v => String(v ?? '')},
    [JobProperty.Items]: {changeRequestField: 'Quantity', serialise: v => String(v ?? '')},
    [JobProperty.AcceptedJobTypeID]: {changeRequestField: 'AcceptedJobTypeID', serialise: v => String(v ?? '')},
    [JobProperty.DGClass]: {changeRequestField: 'DGClass', serialise: v => String(v ?? '')},
    [JobProperty.Direct]: {changeRequestField: 'Direct', serialise: v => v ? 'true' : 'false'},
    [JobProperty.FromContactName]: {changeRequestField: 'FromContactName', serialise: v => String(v ?? '')},
    [JobProperty.FromContactPhone]: {changeRequestField: 'FromContactPhone', serialise: v => String(v ?? '')},
    [JobProperty.ToContactName]: {changeRequestField: 'ToContactName', serialise: v => String(v ?? '')},
    [JobProperty.ToContactPhone]: {changeRequestField: 'ToContactPhone', serialise: v => String(v ?? '')},
};

/** Datetime fields gated for partner jobs — handled inline so the timezone from the picker survives. */
export const PARTNER_GATED_DATETIME_FIELDS = new Set<string>([
    JobProperty.Date,
    JobProperty.PuTime,
    JobProperty.DeliverBy,
    JobProperty.BookedTime,
]);

/** Serialise an AddressViewModel into the JSON payload the change-request dialog expects. */
export function serialisePartnerAddress(addr: IAddressViewModel): string {
    return JSON.stringify({
        addressLine1: addr.addressLine1 ?? '',
        addressLine2: addr.addressLine2 ?? '',
        addressLine3: addr.addressLine3 ?? '',
        addressLine4: addr.addressLine4 ?? '',
        addressLine5: addr.addressLine5 ?? '',
        addressLine6: addr.addressLine6 ?? '',
        addressLine7: addr.addressLine7 ?? '',
        addressLine8: addr.addressLine8 ?? '',
        fullAddress: addr.fullAddress ?? '',
    });
}

export const emptyTextDialog: TextDialogState = {
    open: false,
    title: '',
    label: '',
    initialValue: '',
    field: '',
};

/** Date fields that can cascade across a job family (mirrors JobController.IsDateCascadeField). */
export const DATE_CASCADE_FIELDS = new Set<string>([JobProperty.Date, JobProperty.BookedTime]);

export interface CascadeDialogState {
    open: boolean;
    jobNumber: string;
    newDateLabel: string;
    members: DateCascadeFamilyMember[];
}

export const emptyCascadeDialog: CascadeDialogState = {
    open: false,
    jobNumber: '',
    newDateLabel: '',
    members: [],
};
