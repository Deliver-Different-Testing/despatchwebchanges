import {useCallback} from 'react';
import type {IJob} from '../JobDetails.types';
import JobRelationshipType from '../../../../types/enums/job-relationship-type.enum';
import {loadDialog} from '../../../dialogs/dialogRegistry';
import {getPriceBreakdowns} from '../../../../api/pricingBreakdownApi';
import {getSplitPricingBreakdown} from '../../../../api/splitPriceBreakdownApi';
import type {RefObject} from 'react';
import type {UseJobActionsOptions} from './useJobActions.types';
import type {useTextDialog} from './useTextDialog';

interface UsePricingActionsParams {
    checkForRateChange: UseJobActionsOptions['checkForRateChange'];
    invalidateAllJobDetails: UseJobActionsOptions['invalidateAllJobDetails'];
    isNetworkPartner: UseJobActionsOptions['isNetworkPartner'];
    isRecurringJob: UseJobActionsOptions['isRecurringJob'];
    isUsCustomer: UseJobActionsOptions['isUsCustomer'];
    jobRef: RefObject<IJob | undefined>;
    onNavigateToJob: UseJobActionsOptions['onNavigateToJob'];
    onRequestPartnerChange: UseJobActionsOptions['onRequestPartnerChange'];
    openTextDialogAsync: ReturnType<typeof useTextDialog>['openTextDialogAsync'];
    refreshAndNotify: UseJobActionsOptions['refreshAndNotify'];
    relatedJobs: UseJobActionsOptions['relatedJobs'];
    showToast: UseJobActionsOptions['showToast'];
}

export function usePricingActions({checkForRateChange, invalidateAllJobDetails, isNetworkPartner, isRecurringJob, isUsCustomer, jobRef, onNavigateToJob, onRequestPartnerChange, openTextDialogAsync, refreshAndNotify, relatedJobs, showToast}: UsePricingActionsParams) {
    const handlePricingClick = useCallback(async (hideRecalculate?: boolean) => {
        const j = jobRef.current;
        if (!j) return;
        // A network partner sees their pay, not the tenant's pricing. The server substitutes
        // CourierPayment / CourierFuel for the breakdown rows and returns no split grid, so every
        // NP path — split or not, invoiced or not — is the flat dialog in partner view.
        if (isNetworkPartner) {
            const payLines = await getPriceBreakdowns(j.id, j.preBook, j.isArchived);
            (await loadDialog('PriceBreakdown')).setToastService({showToast});
            await (await loadDialog('PriceBreakdown')).open(
                payLines, j.id, j.preBook, j.isArchived, isUsCustomer, true, undefined, undefined, {partnerView: true},
            );
            return;
        }
        if (j.isInvoiced) {
            showToast(`Job ${j.jobNo} is invoiced, so it can't be modified.`, 'warning');
            return;
        }
        // Partner-side mirrors don't carry the owner's customer breakdown. The only
        // commercially-meaningful field here is PartnerAgreedRate, which is set when
        // the job is dispatched and can only change through a Manual change request.
        // Capture the new rate via the regular edit dialog first, then open the
        // change-request dialog with the field + value locked so the user only
        // adds a reason for the counterparty.
        if (j.isPartnerJob) {
            // A locked partner job is view-only; the partner mirror carries no
            // local breakdown to display, so surface the state rather than
            // opening the editable agreed-rate flow.
            if (j.locked) {
                showToast(`${j.jobNo} is locked — pricing is read-only.`, 'info');
                return;
            }
            if (!onRequestPartnerChange) {
                showToast(`${j.jobNo} is managed by a partner. Use Request Change to negotiate the agreed rate.`, 'info');
                return;
            }
            const newRate = await openTextDialogAsync(
                'New agreed rate',
                'Agreed rate…',
                'PartnerAgreedRate',
                '',
                'Continue',
            );
            if (newRate === null || newRate.trim() === '') return;
            onRequestPartnerChange('PartnerAgreedRate', newRate.trim(), true);
            return;
        }
        // Every split job — parent or child — shares one price breakdown view: the per-leg grid,
        // fetched from the parent and editable from any of them. Saves always land on the parent,
        // which re-derives each leg, so the legs keep summing to the parent. A child opens it with
        // its own leg highlighted.
        const isSplitParent = j.jobRelationshipTypeId === JobRelationshipType.SplitParent;
        const isSplitChild = j.jobRelationshipTypeId === JobRelationshipType.SplitChild;
        if (isSplitParent || isSplitChild) {
            const parentJob = isSplitChild && j.rootParentId != null
                ? relatedJobs.find(rj => rj.id === j.rootParentId)
                : undefined;
            const splitParentId = isSplitChild ? parentJob?.id : j.id;
            const splitParentIsArchived = isSplitChild
                ? (parentJob?.isArchived ?? j.isArchived ?? false)
                : (j.isArchived ?? false);
            const splitBreakdown = splitParentId != null
                ? await getSplitPricingBreakdown(splitParentId, splitParentIsArchived)
                : undefined;
            if (splitBreakdown) {
                (await loadDialog('SplitPricingBreakdown')).setToastService({showToast});
                await (await loadDialog('SplitPricingBreakdown')).open(splitBreakdown, {
                    readOnly: !!j.locked || !!parentJob?.locked,
                    highlightLegId: isSplitChild ? j.id : undefined,
                });
                await refreshAndNotify();
                return;
            }
        }

        const breakdowns = await getPriceBreakdowns(j.id, j.preBook, j.isArchived);
        const isUsingOldAmountMethod = !isUsCustomer && breakdowns.length === 0;
        if (isUsingOldAmountMethod) {
            (await loadDialog('SimplePriceEdit')).setToastService({showToast});
            await (await loadDialog('SimplePriceEdit')).open({
                jobId: j.id,
                jobNumber: j.jobNo,
                currentCharge: j.charge,
                isPrebook: j.preBook,
                isBulk: j.isBulkJob,
                hideRecalculate: hideRecalculate === true,
                readOnly: !!j.locked,
            });
        } else {
            // Reached only when the split-breakdown lookup above found nothing to show (e.g. no
            // pricing items or no live legs at all) — an unusual fallback, not the normal split path.
            const parentJob = isSplitChild && j.rootParentId != null
                ? relatedJobs.find(rj => rj.id === j.rootParentId)
                : undefined;
            const managedElsewhere = parentJob
                ? {parentJobNumber: parentJob.jobNo, onNavigateToParent: () => onNavigateToJob?.(parentJob.id)}
                : undefined;
            (await loadDialog('PriceBreakdown')).setToastService({showToast});
            await (await loadDialog('PriceBreakdown')).open(
                breakdowns, j.id, j.preBook, j.isArchived, isUsCustomer,
                isSplitChild ? true : !!j.locked,
                managedElsewhere,
            );
        }
        await refreshAndNotify();
    }, [isUsCustomer, isNetworkPartner, showToast, refreshAndNotify, onRequestPartnerChange, openTextDialogAsync, relatedJobs, onNavigateToJob, jobRef]);

    const handleEditMilesClick = useCallback(async () => {
        const j = jobRef.current;
        if (!j || isNetworkPartner) return;
        if (j.isInvoiced) {
            showToast(`Job ${j.jobNo} is invoiced, so it can't be modified.`, 'warning');
            return;
        }
        const dialog = await loadDialog('EditMiles');
        dialog.setToastService({showToast});
        const result = await dialog.open({
            jobId: j.id,
            jobNumber: j.jobNo,
            miles: j.distance,
            isManual: !!j.distanceIsManual,
            readOnly: !!j.locked,
            unit: isUsCustomer ? 'miles' : 'km',
        });
        if (!result) return;
        const distanceLabel = isUsCustomer ? 'Miles' : 'Distance';
        showToast(
            result.priceLocked
                ? `${distanceLabel} saved on ${j.jobNo}. The price was set by hand, so it wasn't recalculated.`
                : `${distanceLabel} saved and ${j.jobNo} re-rated`,
            result.priceLocked ? 'info' : 'success',
        );
        await refreshAndNotify();
    }, [isNetworkPartner, showToast, refreshAndNotify, isUsCustomer, jobRef]);

    const handleEditDimensions = useCallback(async () => {
        const j = jobRef.current;
        if (!j) return;
        (await loadDialog('EditParcelDimensions')).setToastService({showToast});
        // Partner jobs route through the change-request dialog: the dimensions
        // dialog captures the parcels (no API call, no success toast) and we
        // forward them to the locked confirmation dialog so the user adds a
        // reason and the partner can approve. Bulk jobs never have a partner
        // pairing, so they keep the direct save path.
        // On the Recurring Jobs page j.id is a booking id, numbered independently of live jobs.
        const isBooking = Boolean(j.preBook || isRecurringJob);
        const partnerMode = Boolean(j.isPartnerJob && !j.isBulkJob && !isBooking && onRequestPartnerChange);
        const target = isBooking
            ? {kind: 'booking' as const, bookingId: j.id}
            : j.isBulkJob
                ? {kind: 'bulk' as const, bulkJobId: j.id}
                : {kind: 'job' as const, jobId: j.id};
        const result = await (await loadDialog('EditParcelDimensions')).showEditParcelDimensionsDialog({
            target,
            jobNumber: j.jobNo,
            parcels: j.parcelDimensions || [],
            isUsCustomer: isUsCustomer,
            jobWeight: j.weight,
            calculateDimsOncePerJob: j.calculateDimsOncePerJob,
            partnerMode,
            readOnly: !!j.locked,
        });
        if (!result) return;
        if (partnerMode && onRequestPartnerChange) {
            const payload = JSON.stringify({
                parcels: result.parcels,
                weight: result.totalWeight > 0 ? result.totalWeight : undefined,
                calculateDimsOncePerJob: result.calculateDimsOncePerJob,
            });
            onRequestPartnerChange('Packages', payload, true);
            return;
        }
        await Promise.all([refreshAndNotify(), invalidateAllJobDetails()]);
        if (target.kind === 'job') {
            const jobForRate = j.rootParentId
                ? (relatedJobs.find(rj => rj.id === j.rootParentId) ?? j)
                : j;
            if (!jobForRate.ratedManually) {
                await checkForRateChange(jobForRate);
            }
        }
    }, [isUsCustomer, isRecurringJob, showToast, refreshAndNotify, checkForRateChange, invalidateAllJobDetails, relatedJobs, onRequestPartnerChange, jobRef]);

    return {
        handlePricingClick,
        handleEditMilesClick,
        handleEditDimensions,
    };
}
