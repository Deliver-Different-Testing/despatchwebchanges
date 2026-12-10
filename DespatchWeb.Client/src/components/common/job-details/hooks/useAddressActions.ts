import {useCallback} from 'react';
import type {IJob, IAddressViewModel} from '../JobDetails.types';
import {JobProperty} from '../../../../types/enums/job-property.enum';
import {AddressType} from '../../../../types/enums/address-type.enum';
import {loadDialog} from '../../../dialogs/dialogRegistry';
import {setManualMiles} from '../../../../api/jobDetailApi';
import {errorMessageOf} from '../../../../utils/errorMessage';
import type {RefObject} from 'react';
import type {UseJobActionsOptions} from './useJobActions.types';
import type {useTextDialog} from './useTextDialog';
import {serialisePartnerAddress} from './jobActionsHelpers';

interface UseAddressActionsParams {
    isUsCustomer: UseJobActionsOptions['isUsCustomer'];
    jobRef: RefObject<IJob | undefined>;
    onRequestPartnerChange: UseJobActionsOptions['onRequestPartnerChange'];
    openTextDialog: ReturnType<typeof useTextDialog>['openTextDialog'];
    refreshAndNotify: UseJobActionsOptions['refreshAndNotify'];
    showToast: UseJobActionsOptions['showToast'];
    updateAddress: UseJobActionsOptions['updateAddress'];
}

export function useAddressActions({isUsCustomer, jobRef, onRequestPartnerChange, openTextDialog, refreshAndNotify, showToast, updateAddress}: UseAddressActionsParams) {
    // ── Address Handlers ───────────────────────────────────────────
    const handleEditAddress = useCallback(async (isDelivery: boolean) => {
        const j = jobRef.current;
        if (!j) return;
        const existing = isDelivery ? j.deliveryAddress : j.pickupAddress;
        const result = await (await loadDialog('EditAddress')).open(
            existing,
            undefined,
            undefined,
            undefined,
            isUsCustomer,
            undefined,
            isDelivery ? AddressType.Delivery : AddressType.Pickup,
            !!j.locked,
        );
        if (!result) return;
        // Partner-job address edits never write locally — forward the captured
        // address (as the JSON shape the change-request dialog expects) to
        // the locked confirmation dialog. Only an approved change request
        // mutates the address on either side.
        if (j.isPartnerJob && onRequestPartnerChange) {
            const changeField = isDelivery ? 'DeliveryAddress' : 'PickupAddress';
            onRequestPartnerChange(changeField, serialisePartnerAddress(result as IAddressViewModel), true);
            return;
        }
        const lookUpMilesAgain = j.distanceIsManual
            && await (await loadDialog('ManualMilesAddress')).open({
                jobNumber: j.jobNo,
                miles: j.distance,
                unit: isUsCustomer ? 'miles' : 'km',
            }) === 'lookup';
        await updateAddress({job: j, address: result, isDelivery});
        if (lookUpMilesAgain) {
            try {
                await setManualMiles(j.id, null, 'Address changed, miles looked up again');
                showToast(`${j.jobNo} miles looked up again and re-rated`, 'success');
            } catch (e) {
                showToast(`${j.jobNo} address saved, but the miles could not be looked up again: ${errorMessageOf(e, 'Try again from the miles dialog.')}`, 'error');
            }
        }
        await refreshAndNotify();
    }, [isUsCustomer, updateAddress, refreshAndNotify, onRequestPartnerChange, showToast, jobRef]);

    const handleEditPickupAddress = useCallback(() => handleEditAddress(false), [handleEditAddress]);

    const handleEditDeliveryAddress = useCallback(() => handleEditAddress(true), [handleEditAddress]);

    const handleEditFromContact = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        openTextDialog('Edit from contact name', 'From contact name…', JobProperty.FromContactName, j.fromContactName);
    }, [openTextDialog, jobRef]);

    const handleEditToContact = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        openTextDialog('Edit to contact name', 'To contact name…', JobProperty.ToContactName, j.deliverToContact);
    }, [openTextDialog, jobRef]);

    const handleEditFromContactPhone = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        openTextDialog('Edit from contact phone', 'From contact phone…', JobProperty.FromContactPhone, j.fromContactNumber);
    }, [openTextDialog, jobRef]);

    const handleEditToContactPhone = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        openTextDialog('Edit to contact phone', 'To contact phone…', JobProperty.ToContactPhone, j.toContactPhone);
    }, [openTextDialog, jobRef]);

    return {
        handleEditPickupAddress,
        handleEditDeliveryAddress,
        handleEditFromContact,
        handleEditToContact,
        handleEditFromContactPhone,
        handleEditToContactPhone,
    };
}
