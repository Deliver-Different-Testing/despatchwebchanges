import React, {useCallback, useEffect, useRef, useState} from 'react';
import {Box, Menu, NumberInput, Paper, Stack, Text, Tooltip} from '@mantine/core';
import {useDisclosure} from '@mantine/hooks';
import {
    ArrowLeftRight,
    Ban,
    BadgeDollarSign,
    Calendar,
    ChevronFirst,
    ChevronRight,
    CircleHelp,
    Clock,
    Mail,
    MailOpen,
    Plus,
    Redo2,
    Send,
    Split,
    Undo2,
    UserMinus,
    UserPlus,
} from 'lucide-react';
import {IconPinned, IconPlaneOff, IconTruck} from '@tabler/icons-react';

import {Icon} from '../common/icon/Icon';

import type {AppPage, DispatchJob} from '../../types/dispatchJob';
import type {ShowToastFn} from '../../services/toastService';
import * as api from '../../api/jobListApi';
import {jobChangeRequestApi} from '../../api/jobChangeRequestApi';
import {executeDispatchConfirmation} from '../dialogs/dispatch-dialog/executeDispatch';
import {queryClient, queryKeys} from '../../api/queryClient';
import {openAddEventDialog} from '../dialogs/add-event-dialog';
import {openEventGroupDialog} from '../dialogs/event-group-dialog';
import {executeSplitJobFlow} from '../../services/splitJobFlow';
import {DispatchDialog, type DispatchConfirmation, type DispatchType} from '../dialogs/dispatch-dialog';
import {isAgentScopedSession, stopJobCountFor} from '../dialogs/dispatch-dialog/dispatchSession';
import {SendToLiveConfirmationDialog} from '../dialogs/send-to-live-confirmation-dialog';
import {RestoreConfirmationDialog} from '../dialogs/restore-confirmation-dialog';
import {useChangeCourierFlow} from '../dialogs/change-courier-dialog';
import type {RestorePodImpactSummary} from '../dialogs/restore-confirmation-dialog';
import {needsRestoreConfirmation, summarisePodImpact} from '../../services/restorePodImpact';
import {SplitJobProgressDialog} from '../dialogs/split-job-progress-dialog';
import {DialogFooter, DialogHeader, DialogShell, dialogContentBg, sectionPaperProps} from '../dialogs/shared/mantine';
import {type HeaderVariant} from '../dialogs/shared/mantine/styles';
import {openJobInSearch} from '../../services/navigationService';
import JobInternalStatusEnum from "../../types/enums/job-internal-status.enum";
import {NationwideSpeedId} from "../../constants/constants";
import {requireDialog} from '../dialogs/dialogRegistry';
import {canReturnToSender} from '../common/job-actions-menu/sharedJobActions';
import {bookReturnForJob} from '../../pages/jobActionDialogs';
import {errorMessageOf} from '../../utils/errorMessage';
import {pendingChangeMessage} from '../../utils/pendingChangeMessage';

// Nationwide speed constant
const INTERNAL_STATUS_REPRICE = JobInternalStatusEnum.Reprice;

interface ContextMenuPosition {
    mouseX: number;
    mouseY: number;
}

interface JobListContextMenuProps {
    job: DispatchJob | null;
    position: ContextMenuPosition | null;
    onClose: () => void;
    appPage: AppPage;
    showToast: ShowToastFn;
    onRefresh?: () => void;
    onAddStop?: (job: DispatchJob) => void;
    isUsCustomer?: boolean;
}

// Static cache for event groups
let eventGroupsCache: api.EventGroupItem[] = [];
let eventGroupsLoading = false;

export const JobListContextMenu: React.FC<JobListContextMenuProps> = ({
    job,
    position,
    onClose,
    appPage,
    showToast,
    onRefresh,
    onAddStop,
}) => {
    const [lateDialogOpen, {open: openLateDialog, close: closeLateDialog}] = useDisclosure(false);
    const [lateType, setLateType] = useState<'pickup' | 'delivery'>('pickup');
    const [lateMinutes, setLateMinutes] = useState('');
    const [confirmDialogOpen, {open: openConfirmDialog, close: closeConfirmDialog}] = useDisclosure(false);
    const [restoreConfirm, setRestoreConfirm] = useState<RestorePodImpactSummary | null>(null);
    const [restoreChecking, setRestoreChecking] = useState(false);
    const [confirmDialogConfig, setConfirmDialogConfig] = useState<{
        title: string;
        message: string;
        onConfirm: () => Promise<void>;
        icon?: React.ReactNode;
        variant?: HeaderVariant;
        confirmLabel?: string;
    } | null>(null);
    const [sendToLiveTarget, setSendToLiveTarget] = useState<{id: number; jobNo: string} | null>(null);
    const [splitJobLoading, setSplitJobLoading] = useState(false);
    const [eventGroups, setEventGroups] = useState<api.EventGroupItem[]>(eventGroupsCache);
    const [eventGroupsAnchor, setEventGroupsAnchor] = useState<{top: number; left: number} | null>(null);
    const [dispatchDialog, setDispatchDialog] = useState<{
        open: boolean;
        initialType: DispatchType;
    }>({open: false, initialType: 'Courier'});

    // Capture job reference for dialogs that outlive the context menu
    const dialogJobRef = useRef<DispatchJob | null>(null);
    if (job) dialogJobRef.current = job;

    const open = Boolean(position) && Boolean(job);

    // Preload event groups
    useEffect(() => {
        if (eventGroupsCache.length > 0 || eventGroupsLoading) return;
        eventGroupsLoading = true;
        api.getEventGroups()
            .then((groups) => {
                eventGroupsCache = groups;
                setEventGroups(groups);
            })
            .catch(() => {
                eventGroupsCache = [];
            })
            .finally(() => {
                eventGroupsLoading = false;
            });
    }, []);

    const closeAll = useCallback(() => {
        onClose();
        setEventGroupsAnchor(null);
    }, [onClose]);

    const refresh = useCallback(() => {
        if (onRefresh) onRefresh();
    }, [onRefresh]);

    // Archived-job "Change paid courier" flow: eligibility gate + dialog + blocked popup.
    const {openChangeCourier, changeCourierDialogs, changeCourierActive} = useChangeCourierFlow({
        showToast,
        onChanged: refresh,
    });

    const isNetworkPartner = isAgentScopedSession();
    const hasOpenDialog = lateDialogOpen || confirmDialogOpen || restoreConfirm !== null || splitJobLoading || dispatchDialog.open || sendToLiveTarget !== null || changeCourierActive;
    if (!job && !hasOpenDialog) return null;

    // Use prop when available, fall back to ref for dialogs that outlive the menu
    const activeJob = job ?? dialogJobRef.current;
    if (!activeJob) return null;

    // ── Action Handlers ──────────────────────────────────────────────

    const handleMarkReadUnread = async () => {
        closeAll();
        try {
            await api.updateJobReadStatus(activeJob.linkedJobId ?? activeJob.id, !activeJob.hasBeenRead);
            showToast(activeJob.hasBeenRead ? 'Job marked as unread' : 'Job marked as read', 'success');
            refresh();
        } catch (err) {
            showToast(errorMessageOf(err, "Couldn't update the job's read status. Check your connection and try again."), 'error');
        }
    };

    const handleUnassignFlight = () => {
        closeAll();
        setConfirmDialogConfig({
            title: 'Unassign flight?',
            confirmLabel: 'Unassign flight',
            message: `Are you sure you wish to unassign flight ${activeJob.assignedFlight?.flightNumber} from ${activeJob.jobNo}?`,
            icon: <Icon tabler={IconPlaneOff}/>,
            variant: 'warning',
            onConfirm: async () => {
                try {
                    await api.restoreNationwideJob(activeJob.id);
                    showToast(`${activeJob.assignedFlight?.flightNumber} unassigned`, 'success');
                    refresh();
                } catch (err) {
                    showToast(errorMessageOf(err, "Couldn't unassign the flight. Check your connection and try again."), 'error');
                }
            },
        });
        openConfirmDialog();
    };

    // The partner decides: it voids its copy if it hasn't picked the job up, and this job then comes back unlinked.
    const handleRecallFromPartner = () => {
        closeAll();
        const partner = activeJob.sentToPartnerName ?? 'the partner';
        setConfirmDialogConfig({
            title: 'Recall job from partner?',
            confirmLabel: 'Recall job',
            message: `Ask ${partner} to hand ${activeJob.jobNo} back. If they haven't picked it up, their copy is voided and the job returns to your dispatch. If they have, the recall is refused.`,
            icon: <Icon lucide={Undo2}/>,
            variant: 'warning',
            onConfirm: async () => {
                try {
                    const result = await jobChangeRequestApi.create({jobId: activeJob.id, fieldName: 'Recall'});
                    if (result.success && result.peerForwardWarning) {
                        showToast(`Recall saved, but ${partner} was not notified (${result.peerForwardWarning}). Contact support.`, 'warning');
                        refresh();
                    } else if (result.success) {
                        showToast(`Recall sent to ${partner}. ${activeJob.jobNo} comes back to your dispatch once they accept.`, 'info');
                        refresh();
                    } else {
                        showToast(result.message ?? "Couldn't recall the job.", 'error');
                    }
                } catch (err) {
                    showToast(errorMessageOf(err, "Couldn't recall the job. Check your connection and try again."), 'error');
                }
            },
        });
        openConfirmDialog();
    };

    const handleUnassignAgent = () => {
        closeAll();
        setConfirmDialogConfig({
            title: 'Unassign agent?',
            confirmLabel: 'Unassign agent',
            message: `Are you sure you wish to unassign agent ${activeJob.assignedAgent?.agentName} from ${activeJob.jobNo}?`,
            icon: <Icon lucide={UserMinus}/>,
            variant: 'warning',
            onConfirm: async () => {
                try {
                    await api.restoreNationwideJob(activeJob.id);
                    showToast(`${activeJob.assignedAgent?.agentName} unassigned`, 'success');
                    refresh();
                } catch (err) {
                    showToast(errorMessageOf(err, "Couldn't unassign the agent. Check your connection and try again."), 'error');
                }
            },
        });
        openConfirmDialog();
    };

    const handleAddStop = () => {
        closeAll();
        if (onAddStop) onAddStop(activeJob);
    };

    const handleLatePickup = () => {
        closeAll();
        setLateType('pickup');
        setLateMinutes('');
        openLateDialog();
    };

    const handleLateDelivery = () => {
        closeAll();
        setLateType('delivery');
        setLateMinutes('');
        openLateDialog();
    };

    const handleLateSubmit = async () => {
        closeLateDialog();
        const mins = parseInt(lateMinutes, 10);
        const targetJob = dialogJobRef.current;
        if (isNaN(mins) || mins <= 0 || !targetJob) return;

        try {
            await api.lateCall({
                jobId: targetJob.id,
                lateType: lateType === 'pickup' ? 1 : 2,
                lateTime: mins,
                calculationRequired: true,
            });
            showToast('Late call applied', 'success');
            refresh();
        } catch {
            showToast(`Couldn't apply the late ${lateType}. Check your connection and try again.`, 'error');
        }
    };

    const handleReprice = async () => {
        closeAll();
        try {
            const response = await api.moveJobToReprice(activeJob.id);
            if (response?.pending) showToast(pendingChangeMessage(activeJob.jobNo), 'info');
            else showToast(`Job ${activeJob.jobNo} sent for repricing`, 'success');
            refresh();
        } catch (err) {
            showToast(errorMessageOf(err, "Couldn't reprice the job. Check your connection and try again."), 'error');
        }
    };

    const handleAddTaskOther = async () => {
        closeAll();
        await openAddEventDialog({
            job: {
                id: activeJob.id,
                jobNo: activeJob.jobNo,
                client: activeJob.client ?? '',
                clientId: activeJob.clientId,
            },
            toastService: {showToast},
        });
        refresh();
    };

    const handleEventGroup = async (groupId: number) => {
        setEventGroupsAnchor(null);
        closeAll();
        try {
            const saved = await openEventGroupDialog({
                eventGroupId: groupId,
                jobId: activeJob.id,
                jobNumber: activeJob.jobNo,
                toastService: {showToast},
            });
            if (saved) refresh();
        } catch (error) {
            console.error('Error in event group dialog:', error);
        }
    };

    const openDispatchDialog = (initialType: DispatchType) => {
        closeAll();
        setDispatchDialog({open: true, initialType});
    };

    // Assign an agent from the dispatch dialog: gate on a flight being assigned, then
    // assign and report whether the agent was emailed the inbound-agent link.
    const handleDispatchDialogConfirmCourier = async (confirmation: DispatchConfirmation) => {
        // Single-job dispatch from the context menu. The shared executor routes each
        // target to its own endpoint and re-allocates when a courier already exists.
        const targetJob = activeJob;
        try {
            const {message, severity} = await executeDispatchConfirmation(
                {
                    id: targetJob.id,
                    jobNo: targetJob.jobNo,
                    assignedCourierId: targetJob.assignedCourier?.id,
                },
                confirmation,
            );
            showToast(message, severity);
            await queryClient.invalidateQueries({queryKey: queryKeys.jobs.all});
            setDispatchDialog((s) => ({...s, open: false}));
            refresh();
        } catch (err) {
            const message = errorMessageOf(err, "Couldn't dispatch the job. Check your connection and try again.");
            throw new Error(message, {cause: err});
        }
    };

    const handleDispatchDialogConfirmPartner = async (
        partner: {id: number; text: string},
        agreedRate: number,
    ) => {
        const sentJobId = activeJob.id;
        const sentJobNo = activeJob.jobNo;
        const result = await api.sendToPartner(sentJobId, partner.id, agreedRate);
        if (!result.success) {
            throw new Error(result.message || "Couldn't send the job to the partner. Try again.");
        }
        setDispatchDialog((s) => ({...s, open: false}));
        let copied = false;
        try {
            await navigator.clipboard.writeText(sentJobNo);
            copied = true;
        } catch {
            // navigator.clipboard rejects when the document loses focus or runs
            // in an insecure context; to send succeeded, so just skip the copy.
        }
        
        const copySuffix = copied ? ' (job number copied)' : '';
        showToast(
            `Job ${sentJobNo} sent to ${partner.text} — tracking: ${result.trackingNumber}${copySuffix}`,
            'success',
            {label: 'Open', onClick: () => openJobInSearch(sentJobId)},
        );
        refresh();
    };

    const handleSendToLive = () => {
        const target = {id: activeJob.id, jobNo: activeJob.jobNo};
        closeAll();
        setSendToLiveTarget(target);
    };

    const handleSendToLiveConfirm = async (): Promise<void> => {
        if (!sendToLiveTarget) return;
        const {id, jobNo} = sendToLiveTarget;
        try {
            const {jobNumbers} = await api.releaseBulkJob(id);
            const joined = jobNumbers.join(', ');

            let copied = false;
            try {
                await navigator.clipboard.writeText(joined);
                copied = true;
            } catch {
                // clipboard.writeText rejects in insecure contexts or when the
                // document loses focus; release succeeded, so just skip the copy.
            }

            const copySuffix = copied ? ' (copied to clipboard)' : '';
            showToast(
                `Bulk job ${jobNo} sent to live — ${joined}${copySuffix}`,
                'success',
            );
            refresh();
        } catch (err) {
            // Surface the server's message so operators see the real reason
            // ("Bulk job not found", "no releasable rows", SP/trigger mismatch, …)
            // rather than a generic failure string that hides the cause.
            const message = (err as {message?: string})?.message ?? "Couldn't send the bulk job to live. Try again.";
            showToast(message, 'error');
        }
    };

    const handleVoidJob = async () => {
        closeAll();
        try {
            const dialog = await requireDialog('VoidJobConfirmation');
            if (dialog) {
                const result = await dialog.open(
                    {id: activeJob.id, jobNo: activeJob.jobNo, isBulkJob: activeJob.isBulkJob, isArchived: activeJob.isArchived},
                    {showToast},
                );
                if (result?.success) {
                    await queryClient.invalidateQueries({queryKey: queryKeys.jobs.all});
                    refresh();
                }
            }
        } catch {
            // User canceled
        }
    };

    const handleSwapPods = async () => {
        closeAll();
        try {
            const dialog = await requireDialog('SwapPods');
            if (dialog) {
                const result = await dialog.open(activeJob.jobNo, {showToast}, activeJob.client);
                if (result) refresh();
            }
        } catch {
            // User canceled
        }
    };

    const handleSplitJob = () => {
        closeAll();
        const targetJob = dialogJobRef.current ?? activeJob;
        setConfirmDialogConfig({
            title: 'Split job',
            confirmLabel: 'Split job',
            message: 'Are you sure you wish to split this job?',
            icon: <Icon lucide={Split}/>,
            variant: 'primary',
            onConfirm: async () => {
                await executeSplitJobFlow({
                    job: targetJob,
                    showToast,
                    onComplete: refresh,
                    setLoading: setSplitJobLoading,
                });
            },
        });
        openConfirmDialog();
    };

    const handleSetFirstJob = () => {
        closeAll();
        setConfirmDialogConfig({
            title: 'Set first job?',
            confirmLabel: 'Set first job',
            message: 'Are you sure you wish to set this as the First Job?',
            icon: <Icon lucide={ChevronFirst}/>,
            variant: 'primary',
            onConfirm: async () => {
                if (activeJob.courierData?.courierId) {
                    try {
                        await api.setFirstJob(activeJob.id, activeJob.courierData.courierId);
                        showToast('Job set as first job', 'success');
                        refresh();
                    } catch (err) {
                        showToast(errorMessageOf(err, "Couldn't set the first job. Check your connection and try again."), 'error');
                    }
                }
            },
        });
        openConfirmDialog();
    };

    const handleRedispatch = () => {
        // Opens the universal dispatch dialog so the operator can pick any
        // destination (or keep the existing courier). Replaces the previous
        // straight re-allocate so dispatchers can switch destination types.
        openDispatchDialog('Courier');
    };

    const performRestore = async (removeCapturedImages = false) => {
        try {
            await api.addRestoreEvent(activeJob.id);
            await api.restoreJobs([activeJob.id], removeCapturedImages);
            showToast(`Job ${activeJob.jobNo} restored`, 'success');
            // Invalidate job detail (and related/photos) so an open detail panel reflects the
            // reset status, then refresh the list.
            await queryClient.invalidateQueries({queryKey: queryKeys.jobs.all});
            refresh();
        } catch (err) {
            showToast(errorMessageOf(err, "Couldn't restore the job. Check your connection and try again."), 'error');
        }
    };

    const handleRestore = async () => {
        closeAll();
        if (restoreChecking) return;

        // Restoring re-opens a completed job and always clears the POD name, so find out what it
        // would cost before doing it. A failed check falls back to confirming completed jobs only.
        setRestoreChecking(true);
        let summary: RestorePodImpactSummary = {jobsWithPodName: 0, imageCount: 0};
        try {
            summary = summarisePodImpact(await api.getRestorePodImpact([activeJob.id]));
        } catch {
            // Never block a restore on the pre-check.
        } finally {
            setRestoreChecking(false);
        }

        if (needsRestoreConfirmation(!!activeJob.done, summary)) {
            setRestoreConfirm(summary);
            return;
        }
        void performRestore();
    };

    const handleMarkMissing = async () => {
        closeAll();
        try {
            const response = await api.markJobMissing(activeJob.id);
            if (response?.pending) showToast(pendingChangeMessage(activeJob.jobNo), 'info');
            else showToast('Job marked as missing', 'success');
            refresh();
        } catch (err) {
            showToast(errorMessageOf(err, "Couldn't mark the job as missing. Check your connection and try again."), 'error');
        }
    };

    // ── Build Menu Items ──────────────────────────────────────────────

    const AppPageDispatch = 1;
    const AppPageDomestic = 2;
    const AppPageJobSearch = 3;

    const hasChildren = activeJob._groupChildren && activeJob._groupChildren.length > 0;
    const isNationwideSpeed = activeJob.speedId === NationwideSpeedId;
    const notReprice = activeJob.internalStatusId !== INTERNAL_STATUS_REPRICE;
    const isPartnerJob = Boolean(activeJob.isPartnerJob);
    // Outbound = *this* tenant sent the job to a partner (the server sets sentToPartnerName only then). Courier-slot
    // actions and Void stay blocked there; the sender recalls instead. The receiver's copy behaves like a local job.
    const isOutboundPartnerJob = isPartnerJob && Boolean(activeJob.sentToPartnerName);
    const partnerDisabledTooltip = 'This job is managed by a partner';
    const outboundPartnerDisabledTooltip = 'This job has already been sent to a partner';
    // A bulk ("scheduled") row's id is a BulkJobId, which the live-job endpoints would read as an
    // unrelated tucJob, so actions that write to a live job are blocked on it.
    const isScheduledJob = Boolean(activeJob.isBulkJob);
    const scheduledDisabledTooltip = "This action isn't available for scheduled jobs";

    /**
     * Mantine's Menu positions against a target element, but a context menu is
     * anchored to a pointer coordinate — so an empty, fixed-position node is
     * parked where the user right-clicked and used as the target.
     */
    const menuTargetStyle: React.CSSProperties = position
        ? {position: 'fixed', top: position.mouseY, left: position.mouseX, width: 0, height: 0}
        : {display: 'none'};

    /**
     * A menu row, optionally explained by a tooltip. `Menu.Sub` opens on hover
     * rather than click, so the Task Groups submenu keeps its own `Menu` anchored
     * to the row's rect instead — the click-to-open behaviour dispatchers expect.
     */
    const menuItem = (
        key: string,
        {icon, label, onClick, disabled, tooltip, rightSection, closeMenuOnClick, liveJobOnly}: {
            icon: React.ReactNode;
            label: React.ReactNode;
            onClick?: (event: React.MouseEvent<HTMLButtonElement>) => void;
            disabled?: boolean;
            tooltip?: string;
            rightSection?: React.ReactNode;
            closeMenuOnClick?: boolean;
            liveJobOnly?: boolean;
        },
    ) => {
        if (liveJobOnly && isScheduledJob) {
            disabled = true;
            tooltip = scheduledDisabledTooltip;
        }
        const item = (
            <Menu.Item
                leftSection={icon}
                rightSection={rightSection}
                disabled={disabled}
                closeMenuOnClick={closeMenuOnClick}
                onClick={onClick}
            >
                {label}
            </Menu.Item>
        );
        if (!tooltip) return <React.Fragment key={key}>{item}</React.Fragment>;
        return (
            <Tooltip key={key} label={tooltip} position="right" withArrow>
                <div>{item}</div>
            </Tooltip>
        );
    };

    return (
        <>
            {/* The Task Groups submenu sits outside this dropdown; clicks in it must not close the parent. */}
            <Menu
                opened={open}
                onClose={closeAll}
                closeOnClickOutside={!eventGroupsAnchor}
                position="bottom-start"
                withinPortal
                shadow="md"
                width={240}
            >
                <Menu.Target>
                    <div style={menuTargetStyle} aria-hidden="true"/>
                </Menu.Target>
                <Menu.Dropdown style={{minWidth: 200, maxWidth: 320}}>
                    {/* Mark read / Unread */}
                    {menuItem('read', {
                        icon: <Icon lucide={activeJob.hasBeenRead ? Mail : MailOpen} size={16}/>,
                        label: activeJob.hasBeenRead ? 'Mark as Unread' : 'Mark as Read',
                        onClick: handleMarkReadUnread,
                        disabled: activeJob.isArchived || (isScheduledJob && activeJob.linkedJobId == null),
                        tooltip: activeJob.isArchived
                            ? 'Archived jobs cannot be marked as read or unread'
                            : isScheduledJob && activeJob.linkedJobId == null
                                ? "Scheduled jobs can't be marked as read until they're sent to live"
                                : undefined,
                    })}

                    <Menu.Divider/>

                    {/* Unassign Flight (Domestic only) */}
                    {appPage === AppPageDomestic && activeJob.assignedFlight && activeJob.isFlightJob && menuItem('unassign-flight', {
                        liveJobOnly: true,
                        icon: <Icon tabler={IconPlaneOff} size={16}/>,
                        label: 'Unassign flight',
                        onClick: handleUnassignFlight,
                    })}

                    {/* Unassign Agent (Domestic only) */}
                    {appPage === AppPageDomestic && activeJob.assignedAgent && menuItem('unassign-agent', {
                        liveJobOnly: true,
                        icon: <Icon lucide={UserMinus} size={16}/>,
                        label: 'Unassign agent',
                        onClick: handleUnassignAgent,
                    })}

                    {/* Add Stop (Agent jobs) */}
                    {activeJob.isAgentJob && menuItem('add-stop', {
                        icon: <Icon tabler={IconPinned} size={16}/>,
                        label: activeJob.toAirportId && !activeJob.fromAirportId ? 'Add pickup stop' : 'Add delivery stop',
                        onClick: handleAddStop,
                    })}

                    {/* Late Pickup / Delivery (Dispatch or JobSearch) */}
                    {(appPage === AppPageDispatch || appPage === AppPageJobSearch) && [
                        menuItem('late-pickup', {
                            liveJobOnly: true,
                            icon: <Icon lucide={Clock} size={16}/>,
                            label: 'Late pickup',
                            onClick: handleLatePickup,
                            disabled: isPartnerJob,
                            tooltip: isPartnerJob ? partnerDisabledTooltip : undefined,
                        }),
                        menuItem('late-delivery', {
                            liveJobOnly: true,
                            icon: <Icon tabler={IconTruck} size={16}/>,
                            label: 'Late delivery',
                            onClick: handleLateDelivery,
                            disabled: isPartnerJob,
                            tooltip: isPartnerJob ? partnerDisabledTooltip : undefined,
                        }),
                    ]}

                    {(appPage === AppPageDispatch || appPage === AppPageJobSearch) && <Menu.Divider/>}

                    {/* Reprice (Nationwide only) */}
                    {isNationwideSpeed && notReprice && !activeJob.preBook && menuItem('reprice', {
                        liveJobOnly: true,
                        icon: <Icon lucide={BadgeDollarSign} size={16}/>,
                        label: 'Reprice job',
                        onClick: handleReprice,
                        disabled: isPartnerJob,
                        tooltip: isPartnerJob ? partnerDisabledTooltip : undefined,
                    })}

                    {/* Add Task / Task Groups */}
                    {menuItem('add-task', {
                        liveJobOnly: true,
                        icon: <Icon lucide={Plus} size={16}/>,
                        label: 'Add task - Other',
                        onClick: handleAddTaskOther,
                    })}
                    {menuItem('task-groups', {
                        liveJobOnly: true,
                        icon: <Icon lucide={Calendar} size={16}/>,
                        label: 'Task groups',
                        // Opening the submenu must not close the parent — closing it
                        // runs `closeAll`, which clears the anchor we just set.
                        closeMenuOnClick: false,
                        rightSection: <Icon lucide={ChevronRight} size={16} color="var(--mantine-color-dimmed)"/>,
                        onClick: (event) => {
                            const rect = event.currentTarget.getBoundingClientRect();
                            setEventGroupsAnchor({top: rect.top, left: rect.right});
                        },
                    })}

                    <Menu.Divider/>

                    {/* Send to Live (bulk jobs not done) */}
                    {activeJob.isBulkJob && !activeJob.released && menuItem('send-to-live', {
                        icon: <Icon lucide={Send} size={16}/>,
                        label: 'Send to live',
                        onClick: handleSendToLive,
                    })}

                    {/* Send to DFRNT Partner — opens the universal dispatch dialog with
                        the DFRNT Partner radio pre-selected. */}
                    {!isNetworkPartner && menuItem('send-to-partner', {
                        liveJobOnly: true,
                        icon: <Icon lucide={Send} size={16}/>,
                        label: 'Send to partner',
                        onClick: () => openDispatchDialog('DfrntPartner'),
                        disabled: Boolean(activeJob.assignedCourier) || isOutboundPartnerJob,
                        tooltip: isOutboundPartnerJob
                            ? outboundPartnerDisabledTooltip
                            : activeJob.assignedCourier ? 'Restore job before sending to partner' : undefined,
                    })}

                    {isOutboundPartnerJob && menuItem('recall-from-partner', {
                        liveJobOnly: true,
                        icon: <Icon lucide={Undo2} size={16}/>,
                        label: 'Recall from partner',
                        onClick: handleRecallFromPartner,
                    })}

                    {/* Void Job */}
                    {menuItem('void', {
                        icon: <Icon lucide={Ban} size={16}/>,
                        label: 'Void job',
                        onClick: handleVoidJob,
                        disabled: isOutboundPartnerJob,
                        tooltip: isOutboundPartnerJob ? outboundPartnerDisabledTooltip : undefined,
                    })}

                    {/* Swap PODs (completed non-bulk non-prebook) */}
                    {activeJob.done && !activeJob.isBulkJob && !activeJob.preBook && menuItem('swap-pods', {
                        icon: <Icon lucide={ArrowLeftRight} size={16}/>,
                        label: 'Swap PODs',
                        onClick: handleSwapPods,
                    })}

                    {/* Split Job */}
                    {activeJob.allowSplit && !hasChildren && !isPartnerJob && !isNetworkPartner && menuItem('split', {
                        liveJobOnly: true,
                        icon: <Icon lucide={Split} size={16}/>,
                        label: 'Split job',
                        onClick: handleSplitJob,
                    })}

                    <Menu.Divider/>

                    {/* Set First Job */}
                    {!isOutboundPartnerJob && menuItem('set-first', {
                        liveJobOnly: true,
                        icon: <Icon lucide={ChevronFirst} size={16}/>,
                        label: 'Set first job',
                        onClick: handleSetFirstJob,
                    })}

                    {/* Assign… — the unbiased way into the shared modal. Re-Dispatch below
                        only appears once a courier exists, so without this a job that has
                        never been assigned has no route to the dialog from the row. */}
                    {!isOutboundPartnerJob && menuItem('assign', {
                        liveJobOnly: true,
                        icon: <Icon lucide={UserPlus} size={16}/>,
                        label: 'Assign…',
                        onClick: () => openDispatchDialog('Courier'),
                    })}

                    {/* Re-Dispatch */}
                    {activeJob.assignedCourier && !isOutboundPartnerJob && menuItem('redispatch', {
                        liveJobOnly: true,
                        icon: <Icon lucide={Redo2} size={16}/>,
                        label: 'Re-Dispatch',
                        onClick: handleRedispatch,
                    })}

                    {/* Change Paid Courier — archived, completed jobs only. Invoiced/settled
                        jobs are refused by the eligibility pre-check, which explains why. */}
                    {activeJob.isArchived && activeJob.done && !activeJob.isBulkJob && !isNetworkPartner
                        && menuItem('change-courier', {
                        icon: <Icon tabler={IconTruck} size={16}/>,
                        label: 'Change paid courier',
                        onClick: () => void openChangeCourier({id: activeJob.id, jobNo: activeJob.jobNo}),
                    })}

                    {/* Restore — disabled for archived jobs: restore only operates on live
                        (tucJob) rows, so restoring an archived job silently does nothing. */}
                    {menuItem('restore', {
                        liveJobOnly: true,
                        icon: <Icon lucide={Redo2} size={16}/>,
                        label: 'Restore',
                        onClick: () => void handleRestore(),
                        disabled: activeJob.isArchived,
                        tooltip: activeJob.isArchived ? 'Archived jobs cannot be restored' : undefined,
                    })}

                    {canReturnToSender(activeJob) && menuItem('return-to-sender', {
                        liveJobOnly: true,
                        icon: <Icon lucide={Undo2} size={16}/>,
                        label: 'Return to sender',
                        onClick: () => void bookReturnForJob(activeJob, {
                            showToast,
                            refreshDetail: () => onRefresh?.(),
                            refreshLists: () => onRefresh?.(),
                        }),
                    })}

                    {/* Mark Missing */}
                    {menuItem('mark-missing', {
                        liveJobOnly: true,
                        icon: <Icon lucide={CircleHelp} size={16}/>,
                        label: 'Mark missing',
                        onClick: handleMarkMissing,
                    })}
                </Menu.Dropdown>
            </Menu>

            {/* Task Groups Submenu */}
            <Menu
                opened={Boolean(eventGroupsAnchor)}
                onClose={() => setEventGroupsAnchor(null)}
                position="bottom-start"
                withinPortal
                shadow="md"
            >
                <Menu.Target>
                    <div
                        style={eventGroupsAnchor
                            ? {position: 'fixed', top: eventGroupsAnchor.top, left: eventGroupsAnchor.left, width: 0, height: 0}
                            : {display: 'none'}}
                        aria-hidden="true"
                    />
                </Menu.Target>
                <Menu.Dropdown>
                    {eventGroups.length === 0 ? (
                        <Menu.Item disabled>
                            <Text size="sm" c="dimmed">No task groups</Text>
                        </Menu.Item>
                    ) : (
                        eventGroups.map((group) => (
                            <Menu.Item key={group.id} onClick={() => handleEventGroup(group.id)}>
                                {group.text}
                            </Menu.Item>
                        ))
                    )}
                </Menu.Dropdown>
            </Menu>

            {/* Late Call Dialog */}
            <DialogShell
                opened={lateDialogOpen}
                onClose={closeLateDialog}
                label={`Late ${lateType === 'pickup' ? 'pickup' : 'delivery'}`}
            >
                <DialogHeader
                    icon={<Icon lucide={Clock}/>}
                    title={`Late ${lateType === 'pickup' ? 'pickup' : 'delivery'}`}
                    onClose={closeLateDialog}
                />
                <Box p="lg" style={{backgroundColor: dialogContentBg}}>
                    <Paper {...sectionPaperProps}>
                        <Stack gap="sm">
                            <Text size="sm">
                                Enter the number of minutes the courier is running late for{' '}
                                {lateType === 'pickup' ? 'pickup' : 'delivery'}:
                            </Text>
                            <NumberInput
                                data-autofocus
                                label="Minutes"
                                min={1}
                                value={lateMinutes}
                                onChange={(value) => setLateMinutes(value === '' || value === null ? '' : String(value))}
                                onKeyDown={(e) => {
                                    if (e.key === 'Enter') void handleLateSubmit();
                                }}
                            />
                        </Stack>
                    </Paper>
                </Box>
                <DialogFooter
                    onCancel={closeLateDialog}
                    onConfirm={handleLateSubmit}
                    confirmLabel="Apply late call"
                    confirmDisabled={!lateMinutes}
                />
            </DialogShell>

            {/* Restore Completed Job Confirmation */}
                <RestoreConfirmationDialog
                    open={restoreConfirm !== null}
                    count={activeJob.done ? 1 : 0}
                    podImpact={restoreConfirm ?? undefined}
                    onClose={() => setRestoreConfirm(null)}
                    onSwapPod={async () => {
                        setRestoreConfirm(null);
                        await handleSwapPods();
                    }}
                    onConfirm={async (removeCapturedImages) => {
                        setRestoreConfirm(null);
                        await performRestore(removeCapturedImages);
                    }}
                />
                {/* Send to Live Confirmation Dialog */}
                <SendToLiveConfirmationDialog
                    open={sendToLiveTarget !== null}
                    jobNo={sendToLiveTarget?.jobNo ?? ''}
                    onClose={() => setSendToLiveTarget(null)}
                    onConfirm={handleSendToLiveConfirm}
                />
                {/* Split Job Loading Dialog */}
                <SplitJobProgressDialog open={splitJobLoading} jobNo={activeJob.jobNo}/>
                {/* Change Paid Courier (archived jobs) + its blocked popup */}
                {changeCourierDialogs}
                {/* Universal Dispatch Dialog */}
                <DispatchDialog
                    open={dispatchDialog.open}
                    mode={{
                        kind: 'single',
                        jobId: activeJob.id,
                        jobNo: activeJob.jobNo,
                        flags: {
                            isArchived: Boolean(activeJob.isArchived),
                            isBulkJob: Boolean(activeJob.isBulkJob),
                            preBook: Boolean(activeJob.preBook),
                        },
                    }}
                    initialType={dispatchDialog.initialType}
                    existingDestination={activeJob.assignedCourier}
                    stopJobCount={stopJobCountFor(activeJob.jobNo, activeJob.relatedJobs)}
                    existingConNote={activeJob.conNote}
                    isNetworkPartner={isNetworkPartner}
                    onClose={() => setDispatchDialog((s) => ({...s, open: false}))}
                    onDispatchCourier={handleDispatchDialogConfirmCourier}
                    onSendToPartner={handleDispatchDialogConfirmPartner}
                    fetchRate={api.getPartnerRateForJob}
                getPartnerOptions={api.getActivePartnerOptions}
            />

            {/* Generic Confirmation Dialog */}
            <DialogShell
                opened={confirmDialogOpen}
                onClose={closeConfirmDialog}
                label={confirmDialogConfig?.title}
            >
                <DialogHeader
                    icon={confirmDialogConfig?.icon ?? <Icon lucide={CircleHelp}/>}
                    title={confirmDialogConfig?.title}
                    variant={confirmDialogConfig?.variant ?? 'primary'}
                    onClose={closeConfirmDialog}
                />
                <Box p="lg" style={{backgroundColor: dialogContentBg}}>
                    <Paper {...sectionPaperProps}>
                        <Text size="sm">{confirmDialogConfig?.message}</Text>
                    </Paper>
                </Box>
                <DialogFooter
                    onCancel={closeConfirmDialog}
                    onConfirm={async () => {
                        closeConfirmDialog();
                        if (confirmDialogConfig?.onConfirm) {
                            await confirmDialogConfig.onConfirm();
                        }
                    }}
                    confirmLabel={confirmDialogConfig?.confirmLabel ?? 'Confirm'}
                    confirmColor={confirmDialogConfig?.variant === 'warning' ? 'orange' : undefined}
                />
            </DialogShell>
        </>
    );
};
