/**
 * Return to sender
 *
 * Opens with the outbound's account, booking contact, parcels, service, vehicle and references already filled in,
 * its delivery address as the pick-up and its pick-up as the destination, so a correct return is one click.
 * Only what differs needs touching. A quote failure or booking error stays inside the dialog with the form intact.
 */

import React, {useEffect, useMemo, useRef, useState} from 'react';
import {Alert, Anchor, Button, Group, Loader, Paper, Select, SimpleGrid, Stack, Text, TextInput} from '@mantine/core';
import {DateTimePicker} from '@mantine/dates';
import {useQuery} from '@tanstack/react-query';
import {CircleAlert, Undo2} from 'lucide-react';
import dayjs from 'dayjs';
import {Icon} from '../../common/icon/Icon';
import {DialogFooter, DialogHeader, DialogShell, dialogContentBg, dialogSize, sectionLabelProps, sectionPaperProps} from '../shared/mantine';
import {bookReturn, getReturnDraft} from '../../../api/returnJobApi';
import {getContactList} from '../../../api/jobDetailApi';
import {useSpeedList} from '../../../hooks/useRecurringJobsApi';
import {useVehicleSizes} from '../../../hooks/useJobApi';
import {getInputDateFormat} from '../../../utils/dateUtils';
import {errorMessageOf} from '../../../utils/errorMessage';
import type {ShowToastFn} from '../../../services/toastService';
import type {AddressViewModel, EditAddressDialogViewModel} from '../../../types';
import type {ReturnJobRequest, ReturnJobResult} from '../../../types/returnJob';

const PICKER_VALUE_FORMAT = 'YYYY-MM-DD HH:mm';
const API_DATE_FORMAT = 'YYYY-MM-DDTHH:mm:ss';

export interface ReturnToSenderDialogProps {
    open: boolean;
    jobId: number;
    jobNumber: string;
    isUsTenant?: boolean;
    onClose: () => void;
    onBooked: (result: ReturnJobResult) => void;
    editAddress: (address: AddressViewModel, title: string) => Promise<EditAddressDialogViewModel | null>;
    showToast: ShowToastFn;
}

export const addressText = (address: AddressViewModel | null | undefined): string => {
    if (!address) return '';
    if (address.fullAddress?.trim()) return address.fullAddress;
    return [address.addressLine1, address.addressLine2, address.addressLine3, address.addressLine4, address.addressLine5,
        address.addressLine6, address.addressLine7].filter(line => line?.trim()).join(', ');
};

const newIdempotencyKey = (): string =>
    typeof crypto !== 'undefined' && 'randomUUID' in crypto ? crypto.randomUUID() : `${Date.now()}-${Math.random()}`;

const AddressField: React.FC<{label: string; value: string; onChange: () => void; extra?: React.ReactNode; disabled: boolean}> =
    ({label, value, onChange, extra, disabled}) => (
        <Stack gap={4}>
            <TextInput label={label} value={value} readOnly aria-label={label}
                       rightSectionWidth={84}
                       rightSection={<Button variant="subtle" size="compact-sm" onClick={onChange} disabled={disabled}
                                             aria-label={`Change ${label.toLowerCase()}`}>Change</Button>}/>
            {extra}
        </Stack>
    );

export const ReturnToSenderDialog: React.FC<ReturnToSenderDialogProps> = ({
    open, jobId, jobNumber, onClose, onBooked, editAddress, showToast,
}) => {
    const draftQuery = useQuery({
        queryKey: ['returnDraft', jobId],
        queryFn: ({signal}) => getReturnDraft(jobId, {signal}),
        enabled: open,
        staleTime: 0,
        gcTime: 0,
        retry: false,
    });
    const draft = draftQuery.data;
    const speeds = useSpeedList();
    const vehicles = useVehicleSizes();
    const contactsQuery = useQuery({
        queryKey: ['returnDraftContacts', draft?.clientId],
        queryFn: ({signal}) => getContactList(draft!.clientId!, {signal}),
        enabled: open && !!draft?.clientId,
        staleTime: 60_000,
    });

    const [speedId, setSpeedId] = useState<string | null>(null);
    const [vehicleId, setVehicleId] = useState<string | null>(null);
    const [contactId, setContactId] = useState<string | null>(null);
    const [from, setFrom] = useState<AddressViewModel | null>(null);
    const [to, setTo] = useState<AddressViewModel | null>(null);
    const [refA, setRefA] = useState('');
    const [refB, setRefB] = useState('');
    const [ready, setReady] = useState<string | null>(null);
    const [submitting, setSubmitting] = useState(false);
    const [error, setError] = useState<string | null>(null);
    const idempotencyKey = useRef(newIdempotencyKey());
    const seededFor = useRef<number | null>(null);

    useEffect(() => {
        if (!draft || seededFor.current === draft.jobId) return;
        seededFor.current = draft.jobId;
        setSpeedId(draft.speedId != null ? String(draft.speedId) : null);
        setVehicleId(draft.vehicleSizeId != null ? String(draft.vehicleSizeId) : null);
        setContactId(draft.contactId != null ? String(draft.contactId) : null);
        setFrom(draft.from);
        setTo(draft.to);
        setRefA(draft.refA ?? '');
        setRefB(draft.refB ?? '');
    }, [draft]);

    const speedOptions = useMemo(() => (speeds.data ?? []).map(s => ({value: String(s.id), label: s.text})), [speeds.data]);
    const vehicleOptions = useMemo(() => (vehicles.data ?? []).map(v => ({value: String(v.id), label: v.text})), [vehicles.data]);
    const contactOptions = useMemo(() => {
        const options = (contactsQuery.data ?? []).map(c => ({value: String(c.id), label: c.text}));
        if (draft?.contactId != null && draft.contactName && !options.some(o => o.value === String(draft.contactId))) {
            options.unshift({value: String(draft.contactId), label: draft.contactName});
        }
        return options;
    }, [contactsQuery.data, draft]);

    const changeAddress = async (current: AddressViewModel | null, title: string, apply: (a: AddressViewModel) => void) => {
        if (!current) return;
        const edited = await editAddress(current, title);
        if (edited) apply(edited);
    };

    const sendToDepot = () => {
        if (draft?.depot) setTo(draft.depot);
    };

    const book = async () => {
        if (!draft || submitting) return;
        setSubmitting(true);
        setError(null);
        const request: ReturnJobRequest = {idempotencyKey: idempotencyKey.current};
        if (speedId && Number(speedId) !== draft.speedId) request.speedId = Number(speedId);
        if (vehicleId && Number(vehicleId) !== draft.vehicleSizeId) request.vehicleSizeId = Number(vehicleId);
        if (contactId && Number(contactId) !== draft.contactId) request.contactId = Number(contactId);
        if (from && from !== draft.from) request.from = from;
        if (to && to !== draft.to) request.to = to;
        if (refA !== (draft.refA ?? '')) request.refA = refA;
        if (refB !== (draft.refB ?? '')) request.refB = refB;
        if (ready) request.readyTime = dayjs(ready).format(API_DATE_FORMAT);
        try {
            const result = await bookReturn(draft.jobId, request);
            onBooked(result);
        } catch (e) {
            const message = errorMessageOf(e, "Couldn't book the return. Check your connection and try again.");
            setError(message);
            showToast(message, 'error');
        } finally {
            setSubmitting(false);
        }
    };

    const blocked = draft?.ineligible ?? null;
    const loading = draftQuery.isLoading;

    return (
        <DialogShell opened={open} onClose={onClose} size={dialogSize.lg} label="Return to sender">
            <DialogHeader icon={<Icon lucide={Undo2}/>} title="Return to sender" subtitle={`Return of ${jobNumber}`}
                          onClose={onClose} closeDisabled={submitting}/>
            <Stack gap="md" p="lg" style={{backgroundColor: dialogContentBg}}>
                {loading && (
                    <Group justify="center" py={48}><Loader size={32} role="progressbar" aria-label="Loading the return"/></Group>
                )}

                {draftQuery.isError && (
                    <Alert color="red" icon={<Icon lucide={CircleAlert}/>} title="Couldn't load the job" role="region">
                        <Group justify="space-between">
                            <Text size="sm">{errorMessageOf(draftQuery.error, 'Try again in a moment.')}</Text>
                            <Button size="compact-sm" variant="light" onClick={() => void draftQuery.refetch()}>Retry</Button>
                        </Group>
                    </Alert>
                )}

                {blocked && (
                    <Alert color="yellow" icon={<Icon lucide={CircleAlert}/>} title="This job can't be returned here" role="region">
                        {blocked}
                    </Alert>
                )}

                {draft && !blocked && (
                    <>
                        <Paper {...sectionPaperProps}>
                            <Text {...sectionLabelProps}>Job</Text>
                            <SimpleGrid cols={{base: 1, sm: 2}}>
                                <TextInput label="Account" value={draft.accountName ?? ''} readOnly/>
                                <Select label="Booked by" data={contactOptions} value={contactId} onChange={setContactId}
                                        placeholder={draft.contactName ? undefined : 'Account default'} searchable
                                        nothingFoundMessage="No contacts" disabled={submitting} data-autofocus/>
                            </SimpleGrid>
                        </Paper>

                        <Paper {...sectionPaperProps}>
                            <Text {...sectionLabelProps}>Route</Text>
                            <SimpleGrid cols={{base: 1, sm: 2}}>
                                <AddressField label="From" value={addressText(from)} disabled={submitting}
                                              onChange={() => void changeAddress(from, 'Pick-up address', setFrom)}/>
                                <AddressField label="To" value={addressText(to)} disabled={submitting}
                                              onChange={() => void changeAddress(to, 'Destination address', setTo)}
                                              extra={draft.depot && to !== draft.depot ? (
                                                  <Anchor component="button" type="button" size="sm" onClick={sendToDepot}>
                                                      Send to depot instead{draft.depotName ? ` (${draft.depotName})` : ''}
                                                  </Anchor>
                                              ) : undefined}/>
                            </SimpleGrid>
                        </Paper>

                        <Paper {...sectionPaperProps}>
                            <Text {...sectionLabelProps}>Service</Text>
                            <SimpleGrid cols={{base: 1, sm: 3}}>
                                <Select label="Service" data={speedOptions} value={speedId} onChange={setSpeedId} disabled={submitting}/>
                                <Select label="Vehicle" data={vehicleOptions} value={vehicleId} onChange={setVehicleId} disabled={submitting}/>
                                <DateTimePicker label="Ready" placeholder="Now" clearable
                                                value={ready} onChange={setReady}
                                                valueFormat={`${getInputDateFormat()} HH:mm`}
                                                timePickerProps={{format: '24h', withDropdown: true}} disabled={submitting}
                                                aria-label="Ready"/>
                            </SimpleGrid>
                            <TextInput mt="sm" label="Parcels" value={draft.parcelSummary} readOnly
                                       description="The parcels of the original job, carried as they are."/>
                        </Paper>

                        <Paper {...sectionPaperProps}>
                            <Text {...sectionLabelProps}>References</Text>
                            <SimpleGrid cols={{base: 1, sm: 2}}>
                                <TextInput label="Reference A" value={refA} onChange={e => setRefA(e.currentTarget.value)} maxLength={50} disabled={submitting}/>
                                <TextInput label="Reference B" value={refB} onChange={e => setRefB(e.currentTarget.value)} maxLength={50} disabled={submitting}/>
                            </SimpleGrid>
                        </Paper>

                        {error && (
                            <Alert color="red" icon={<Icon lucide={CircleAlert}/>} title="The return wasn't booked" role="region">
                                {error} Your changes are kept; try again.
                            </Alert>
                        )}
                    </>
                )}
            </Stack>
            <DialogFooter onCancel={onClose} onConfirm={() => void book()} confirmLabel="Book return"
                          confirmDisabled={!draft || !!blocked} submitting={submitting} hideConfirm={!!blocked}/>
        </DialogShell>
    );
};
