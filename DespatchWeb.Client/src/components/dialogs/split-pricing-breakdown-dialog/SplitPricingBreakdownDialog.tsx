import React, {useEffect, useMemo, useState} from 'react';
import {Alert, Badge, Box, Button, Group, Text} from '@mantine/core';
import {CircleCheck, Plus, ReceiptText, Split} from 'lucide-react';
import {formatCurrency} from '../../../utils/currencyUtils';
import {errorMessageOf} from '../../../utils/errorMessage';
import type {ShowToastFn} from '../../../services/toastService';
import {Icon} from '../../common/icon/Icon';
import {
    DialogShell,
    DialogHeader,
    dialogContentBg,
    PricingSummaryCards,
    ReasonField,
    isReasonValid,
} from '../shared/mantine';
import type {
    SplitPriceBreakdown,
    SplitPricingAllocationItem,
    SplitPricingAllocationUpdate,
    SplitPricingItemRevenueUpdate,
    SplitPricingLineAllocationItem,
    SplitPricingPreview,
    UpdateSplitPricingBreakdownRequest,
} from '../../../types/splitJobs';
import {computeDialogWidth, distributeAmount, normalizeShares} from './splitPricingBreakdownCalc';
import {
    BASIS_LABELS,
    normalizeEditBreakdown,
    normalizeSplitPreview,
    type CostOverrideEdits,
    type ShareEdits,
} from './splitPricingBreakdownModel';
import {SplitAddItemForm} from './SplitAddItemForm';
import {SplitDeleteItemDialog} from './SplitDeleteItemDialog';
import {SplitLegSummaryCards} from './SplitLegSummaryCards';
import {SplitPricingItemsTable} from './SplitPricingItemsTable';
import {usePricingReasonMode} from '../../../hooks/usePricingReasonMode';

export type SplitPricingResult =
    | {
          action: 'confirm';
          allocation: SplitPricingAllocationItem[];
          lineAllocation: SplitPricingLineAllocationItem[];
      }
    | {action: 'cancel'};

export interface EditModeProps {
    mode: 'edit';
    open: boolean;
    breakdown: SplitPriceBreakdown;
    onClose: () => void;
    onSave: (request: UpdateSplitPricingBreakdownRequest) => Promise<void>;
    onAddItem: (name: string, revenue: number, reason: string) => Promise<SplitPriceBreakdown>;
    onDeleteItem: (pricingBreakdownId: number, reason: string) => Promise<SplitPriceBreakdown>;
    showToast?: ShowToastFn;
    /** True when the job (or its split parent) is locked — view only. */
    readOnly?: boolean;
    /** The viewing split child's own leg, highlighted among the legs shown. */
    highlightLegId?: number;
}

export interface SplitModeProps {
    mode: 'split';
    open: boolean;
    jobNo: string;
    preview: SplitPricingPreview;
    /** Courier name for each leg in `preview.legs` order; missing/null renders as "Unassigned". */
    legCourierNames?: (string | null)[];
    onClose: (result: SplitPricingResult) => void;
    showToast?: ShowToastFn;
}

export type SplitPricingBreakdownDialogProps = EditModeProps | SplitModeProps;

export const SplitPricingBreakdownDialog: React.FC<SplitPricingBreakdownDialogProps> = (props) => {
    const reasonMode = usePricingReasonMode();
    const {open, showToast} = props;
    const isEdit = props.mode === 'edit';
    const readOnly = props.mode === 'edit' && !!props.readOnly;
    const canEdit = isEdit && !readOnly;
    const highlightLegId = props.mode === 'edit' ? props.highlightLegId : undefined;

    const initialBreakdown = useMemo(
        () => (props.mode === 'edit'
            ? normalizeEditBreakdown(props.breakdown)
            : normalizeSplitPreview(props.preview, props.legCourierNames)),
        // eslint-disable-next-line react-hooks/exhaustive-deps -- re-normalize only when the source data changes
        [props.mode === 'edit' ? props.breakdown : props.preview],
    );

    const [breakdownState, setBreakdownState] = useState(initialBreakdown);
    const [revenueEdits, setRevenueEdits] = useState<Record<number, number>>({});
    const [nameEdits, setNameEdits] = useState<Record<number, string>>({});
    const [shareEdits, setShareEdits] = useState<ShareEdits>({});
    const [legShareEdits, setLegShareEdits] = useState<Record<number, number>>({});
    const [costOverrideEdits, setCostOverrideEdits] = useState<CostOverrideEdits>({});
    const [openShareItemId, setOpenShareItemId] = useState<number | null>(null);
    const [isSaving, setIsSaving] = useState(false);
    const [reason, setReason] = useState('');
    const [isAdding, setIsAdding] = useState(false);
    const [addName, setAddName] = useState('');
    const [addReason, setAddReason] = useState('');
    const [deleteReason, setDeleteReason] = useState('');
    const [addRevenue, setAddRevenue] = useState<number | ''>('');
    const [isAddSaving, setIsAddSaving] = useState(false);
    const [confirmDeleteItemId, setConfirmDeleteItemId] = useState<number | null>(null);
    const [isDeleting, setIsDeleting] = useState(false);

    useEffect(() => {
        setBreakdownState(initialBreakdown);
        setRevenueEdits({});
        setNameEdits({});
        setShareEdits({});
        setLegShareEdits({});
        setCostOverrideEdits({});
        setOpenShareItemId(null);
    }, [initialBreakdown]);

    const legKeys = useMemo(() => breakdownState.legs.map((leg) => leg.legKey), [breakdownState.legs]);
    const {revenueLocked, shareLocked} = breakdownState;
    const hasLegShareDefault = Object.keys(legShareEdits).length > 0;

    const rows = useMemo(() => breakdownState.items.map((item) => {
        const allocationByLeg = new Map(item.allocations.map((a) => [a.legKey, a]));
        const revenue = revenueEdits[item.pricingBreakdownId] ?? item.revenue;
        const name = nameEdits[item.pricingBreakdownId] ?? item.name;
        const itemShareOverride = shareEdits[item.pricingBreakdownId];
        const shares = legKeys.map((legKey) =>
            itemShareOverride?.[legKey] ?? legShareEdits[legKey] ?? allocationByLeg.get(legKey)?.sharePercent ?? 0);
        const previewRevenues = distributeAmount(revenue, shares, isEdit ? 'largest' : 'last');
        const totalDerivedCost = item.allocations.reduce((sum, a) => sum + (a.derivedCost ?? 0), 0);
        const previewCosts = distributeAmount(totalDerivedCost, shares, isEdit ? 'largest' : 'last');

        const cells = legKeys.map((legKey, index) => {
            const allocation = allocationByLeg.get(legKey);
            const pendingOverride = costOverrideEdits[item.pricingBreakdownId]?.[legKey];
            const effectiveOverride = pendingOverride !== undefined ? pendingOverride : (allocation?.costOverride ?? null);
            const derivedCost = previewCosts[index] ?? 0;
            const cost = effectiveOverride ?? derivedCost;
            return {
                legKey,
                revenue: previewRevenues[index] ?? 0,
                cost,
                derivedCost,
                isOverridden: effectiveOverride !== null,
                sharePercent: shares[index] ?? 0,
            };
        });

        const totalCost = cells.reduce((sum, c) => sum + c.cost, 0);
        const profit = revenue - totalCost;
        const margin = revenue > 0 ? ((profit / revenue) * 100) : 0;

        return {item, name, revenue, cells, totalCost, totalDerivedCost, profit, margin, hasItemShareOverride: itemShareOverride !== undefined};
    }), [breakdownState.items, legKeys, revenueEdits, nameEdits, shareEdits, legShareEdits, costOverrideEdits, isEdit]);

    const totals = useMemo(() => {
        const totalRevenue = rows.reduce((sum, r) => sum + r.revenue, 0);
        const totalCost = rows.reduce((sum, r) => sum + r.totalCost, 0);
        const profit = totalRevenue - totalCost;
        const margin = totalRevenue > 0 ? ((profit / totalRevenue) * 100) : 0;
        return {totalRevenue, totalCost, profit, margin};
    }, [rows]);

    const legSummaries = useMemo(() => breakdownState.legs.map((leg, index) => {
        const revenue = rows.reduce((sum, r) => sum + (r.cells[index]?.revenue ?? 0), 0);
        const cost = rows.reduce((sum, r) => sum + (r.cells[index]?.cost ?? 0), 0);
        const margin = revenue > 0 ? (((revenue - cost) / revenue) * 100) : 0;
        const sharePercent = totals.totalRevenue > 0 ? (revenue / totals.totalRevenue) * 100 : 0;
        const shareValue = legShareEdits[leg.legKey] ?? (isEdit ? sharePercent : leg.overallSharePercent);
        return {leg, revenue, cost, margin, sharePercent, shareValue};
    }), [breakdownState.legs, rows, totals.totalRevenue, legShareEdits, isEdit]);

    const legShareTotal = useMemo(
        () => Math.round(legSummaries.reduce((sum, l) => sum + l.shareValue, 0)),
        [legSummaries],
    );

    const legRevenueSum = useMemo(() => legSummaries.reduce((sum, l) => sum + l.revenue, 0), [legSummaries]);
    const legsReconcile = Math.abs(legRevenueSum - totals.totalRevenue) < 0.005;

    const hasPendingEdits = Object.keys(revenueEdits).length > 0
        || Object.keys(nameEdits).length > 0
        || Object.keys(shareEdits).length > 0
        || hasLegShareDefault
        || Object.keys(costOverrideEdits).length > 0;

    const handleRevenueChange = (itemId: number, value: number) => {
        setRevenueEdits((prev) => ({...prev, [itemId]: value}));
    };

    const handleNameChange = (itemId: number, value: string) => {
        setNameEdits((prev) => ({...prev, [itemId]: value}));
    };

    const handleShareChange = (itemId: number, changedLegKey: number, newValue: number) => {
        const row = rows.find((r) => r.item.pricingBreakdownId === itemId);
        if (!row) return;
        const currentShares = row.cells.map((c) => c.sharePercent);
        const changedIndex = legKeys.indexOf(changedLegKey);
        if (changedIndex < 0) return;
        const normalized = normalizeShares(currentShares, changedIndex, newValue);
        const legShareMap: Record<number, number> = {};
        legKeys.forEach((legKey, i) => {
            const share = normalized[i];
            if (share !== undefined) legShareMap[legKey] = share;
        });
        setShareEdits((prev) => ({...prev, [itemId]: legShareMap}));
    };

    const handleResetItemShare = (itemId: number) => {
        setShareEdits((prev) => {
            const next = {...prev};
            delete next[itemId];
            return next;
        });
    };

    const handleLegShareChange = (changedLegKey: number, newValue: number) => {
        const currentValues = legSummaries.map((s) => s.shareValue);
        const changedIndex = legKeys.indexOf(changedLegKey);
        if (changedIndex < 0) return;
        const normalized = normalizeShares(currentValues, changedIndex, newValue);
        const nextLegShareEdits: Record<number, number> = {};
        legKeys.forEach((legKey, i) => {
            const share = normalized[i];
            if (share !== undefined) nextLegShareEdits[legKey] = share;
        });
        setLegShareEdits(nextLegShareEdits);
    };

    const handleCostChange = (itemId: number, changedLegKey: number, value: number) => {
        setCostOverrideEdits((prev) => ({...prev, [itemId]: {...prev[itemId], [changedLegKey]: value}}));

        const row = rows.find((r) => r.item.pricingBreakdownId === itemId);
        const changedIndex = legKeys.indexOf(changedLegKey);
        if (!row || changedIndex < 0 || row.totalDerivedCost <= 0) return;

        const newSharePercent = (value / row.totalDerivedCost) * 100;
        const currentShares = row.cells.map((c) => c.sharePercent);
        const normalized = normalizeShares(currentShares, changedIndex, newSharePercent);
        const legShareMap: Record<number, number> = {};
        legKeys.forEach((legKey, i) => {
            const share = normalized[i];
            if (share !== undefined) legShareMap[legKey] = share;
        });
        setShareEdits((prev) => ({...prev, [itemId]: legShareMap}));
    };

    const handleResetCost = (itemId: number, legKey: number) => {
        setCostOverrideEdits((prev) => ({...prev, [itemId]: {...prev[itemId], [legKey]: null}}));
        // The cost edit may have synced this item's share (handleCostChange); undo that too.
        setShareEdits((prev) => {
            const next = {...prev};
            delete next[itemId];
            return next;
        });
    };

    const handleSaveEdit = async () => {
        if (props.mode !== 'edit') return;
        setIsSaving(true);
        try {
            const touchedItemIds = new Set([
                ...Object.keys(revenueEdits).map(Number),
                ...Object.keys(nameEdits).map(Number),
            ]);
            const itemRevenues: SplitPricingItemRevenueUpdate[] = Array.from(touchedItemIds).map((id) => {
                const original = breakdownState.items.find((i) => i.pricingBreakdownId === id);
                return {
                    pricingBreakdownId: id,
                    revenue: revenueEdits[id] ?? original?.revenue ?? 0,
                    ...(nameEdits[id] !== undefined ? {name: nameEdits[id]} : {}),
                };
            });

            const allocations: SplitPricingAllocationUpdate[] = [];
            breakdownState.items.forEach((item) => {
                const itemId = item.pricingBreakdownId;
                const perItemShareMap = shareEdits[itemId];
                if (perItemShareMap) {
                    legKeys.forEach((legKey) => {
                        if (perItemShareMap[legKey] !== undefined) {
                            allocations.push({pricingBreakdownId: itemId, legJobId: legKey, sharePercent: perItemShareMap[legKey]});
                        }
                    });
                } else if (hasLegShareDefault) {
                    legKeys.forEach((legKey) => {
                        allocations.push({pricingBreakdownId: itemId, legJobId: legKey, sharePercent: legShareEdits[legKey]});
                    });
                }
            });
            Object.entries(costOverrideEdits).forEach(([itemId, legCostMap]) => {
                Object.entries(legCostMap).forEach(([legKey, override]) => {
                    if (override === null) {
                        allocations.push({pricingBreakdownId: Number(itemId), legJobId: Number(legKey), resetCostOverride: true});
                    } else if (override !== undefined) {
                        allocations.push({pricingBreakdownId: Number(itemId), legJobId: Number(legKey), costOverride: override});
                    }
                });
            });

            await props.onSave({
                jobId: props.breakdown.jobId,
                isArchived: props.breakdown.isArchived ?? false,
                reason: reason.trim(),
                itemRevenues,
                allocations,
            });
            showToast?.('Split pricing breakdown saved', 'success');
            props.onClose();
        } catch (error) {
            showToast?.(errorMessageOf(error, "Couldn't save the split pricing breakdown. Try again."), 'error');
        } finally {
            setIsSaving(false);
        }
    };

    const handleConfirmSplit = () => {
        if (props.mode !== 'split') return;

        const allocation: SplitPricingAllocationItem[] = breakdownState.legs.map((leg) => ({
            sequence: leg.legKey,
            sharePercent: legShareEdits[leg.legKey] ?? leg.overallSharePercent,
        }));

        const touchedItemIds = new Set([
            ...Object.keys(shareEdits).map(Number),
            ...Object.keys(costOverrideEdits).map(Number),
        ]);
        const lineAllocation: SplitPricingLineAllocationItem[] = [];
        touchedItemIds.forEach((itemId) => {
            const row = rows.find((r) => r.item.pricingBreakdownId === itemId);
            if (!row) return;
            row.cells.forEach((cell) => {
                const override = costOverrideEdits[itemId]?.[cell.legKey];
                lineAllocation.push({
                    pricingBreakdownId: itemId,
                    sequence: cell.legKey,
                    sharePercent: cell.sharePercent,
                    ...(override !== undefined && override !== null ? {costOverride: override} : {}),
                });
            });
        });

        props.onClose({action: 'confirm', allocation, lineAllocation});
    };

    const handleCancel = () => {
        if (props.mode === 'split') {
            props.onClose({action: 'cancel'});
        } else {
            props.onClose();
        }
    };

    const handleAddItem = async () => {
        if (props.mode !== 'edit' || !addName.trim()) return;
        setIsAddSaving(true);
        try {
            const revenue = typeof addRevenue === 'number' ? addRevenue : 0;
            const refreshed = await props.onAddItem(addName, revenue, addReason.trim());
            setBreakdownState(normalizeEditBreakdown(refreshed));
            setIsAdding(false);
            setAddName('');
            setAddRevenue('');
            setAddReason('');
            showToast?.(`Added "${addName}"`, 'success');
        } catch (error) {
            showToast?.(errorMessageOf(error, "Couldn't add price item. Try again."), 'error');
        } finally {
            setIsAddSaving(false);
        }
    };

    const handleConfirmDelete = async () => {
        if (props.mode !== 'edit' || confirmDeleteItemId === null) return;
        setIsDeleting(true);
        try {
            const refreshed = await props.onDeleteItem(confirmDeleteItemId, deleteReason.trim());
            setBreakdownState(normalizeEditBreakdown(refreshed));
            setConfirmDeleteItemId(null);
            setDeleteReason('');
            showToast?.('Price item deleted', 'success');
        } catch (error) {
            showToast?.(errorMessageOf(error, "Couldn't delete price item. Try again."), 'error');
        } finally {
            setIsDeleting(false);
        }
    };

    const closeDeletePrompt = () => {
        setConfirmDeleteItemId(null);
        setDeleteReason('');
    };

    const deletingItemName = breakdownState.items.find((i) => i.pricingBreakdownId === confirmDeleteItemId)?.name;

    return (
        <DialogShell
            opened={open}
            onClose={handleCancel}
            size={computeDialogWidth(legKeys.length)}
            maw="95vw"
            label={isEdit ? 'Price breakdown' : 'Confirm split pricing'}
        >
            <DialogHeader
                icon={<Icon lucide={isEdit ? ReceiptText : Split}/>}
                title={isEdit ? 'Price breakdown' : 'Confirm split pricing'}
                subtitle={isEdit
                    ? (readOnly
                        ? `The parent's original items, split across ${legKeys.length} legs — view only`
                        : `The parent's original items, split across ${legKeys.length} legs — each leg's cost is derived and editable below`)
                    : `${(props as SplitModeProps).jobNo} · ${formatCurrency(totals.totalRevenue)} to divide`}
                onClose={handleCancel}
            />

            <Box p="lg" pb={0} style={{backgroundColor: dialogContentBg}}>
                {props.mode === 'split' ? (
                    <>
                        <Alert color={props.preview.basis === 'EvenSplit' ? 'orange' : 'cyan'} variant="light">
                            {BASIS_LABELS[props.preview.basis]}. The job total stays{' '}
                            {formatCurrency(totals.totalRevenue)} — splitting does not change what the
                            client is invoiced.
                        </Alert>
                        {props.preview.isSynthesised && (
                            <Alert color="cyan" variant="light" mt="sm">
                                This job has no itemised price lines, so a single line is divided across
                                the legs.
                            </Alert>
                        )}
                    </>
                ) : (
                    <Alert color="cyan" variant="light">
                        One breakdown for the whole split, the same from the parent or either leg.
                        Revenue changes are divided across the legs by their share, so the legs
                        always add up to the parent.
                        {highlightLegId != null && " You are viewing this job's leg below, highlighted."}
                    </Alert>
                )}
            </Box>

            <PricingSummaryCards totals={totals}/>

            <Box p="lg" pt={0}>
                <Group justify="space-between" mb="sm" wrap="wrap">
                    <Text fw={600} fz="lg">Legs</Text>
                    <Badge size="sm" variant="light" color={legShareTotal === 100 ? 'gray' : 'red'}>
                        Shares total {legShareTotal}%
                    </Badge>
                </Group>
                <SplitLegSummaryCards
                    legSummaries={legSummaries}
                    highlightLegId={highlightLegId}
                    shareLocked={shareLocked}
                    readOnly={readOnly}
                    onLegShareChange={handleLegShareChange}
                />

                <Group justify="space-between" mb="md" wrap="nowrap">
                    <Text fw={600} fz="lg">Price items</Text>
                    {canEdit && (
                        <Button
                            leftSection={<Icon lucide={Plus}/>}
                            size="sm"
                            onClick={() => setIsAdding(true)}
                            disabled={revenueLocked}
                        >
                            Add item
                        </Button>
                    )}
                </Group>

                {canEdit && isAdding && (
                    <SplitAddItemForm
                        name={addName}
                        revenue={addRevenue}
                        reason={addReason}
                        reasonMode={reasonMode}
                        isSaving={isAddSaving}
                        onNameChange={setAddName}
                        onRevenueChange={setAddRevenue}
                        onReasonChange={setAddReason}
                        onAdd={handleAddItem}
                        onCancel={() => setIsAdding(false)}
                    />
                )}

                <SplitPricingItemsTable
                    legs={breakdownState.legs}
                    rows={rows}
                    canEdit={canEdit}
                    readOnly={readOnly}
                    revenueLocked={revenueLocked}
                    shareLocked={shareLocked}
                    openShareItemId={openShareItemId}
                    onOpenShareItemChange={setOpenShareItemId}
                    onNameChange={handleNameChange}
                    onRevenueChange={handleRevenueChange}
                    onShareChange={handleShareChange}
                    onResetItemShare={handleResetItemShare}
                    onCostChange={handleCostChange}
                    onResetCost={handleResetCost}
                    onDeleteItem={setConfirmDeleteItemId}
                />
            </Box>

            {canEdit && (
                <SplitDeleteItemDialog
                    opened={confirmDeleteItemId !== null}
                    itemName={deletingItemName}
                    isDeleting={isDeleting}
                    reason={deleteReason}
                    reasonMode={reasonMode}
                    onReasonChange={setDeleteReason}
                    onClose={closeDeletePrompt}
                    onConfirm={handleConfirmDelete}
                />
            )}

            {canEdit && hasPendingEdits && (
                <Box px="lg" py="md" style={{borderTop: '1px solid var(--mantine-color-gray-3)'}}>
                    <ReasonField mode={reasonMode} value={reason} onChange={setReason} disabled={isSaving}/>
                </Box>
            )}

            <Group
                justify="space-between"
                px="lg"
                py="md"
                wrap="nowrap"
                style={{
                    backgroundColor: 'var(--dd-surface-container-high)',
                    borderTop: '1px solid var(--mantine-color-gray-3)',
                }}
            >
                <Text size="sm" c="dimmed">
                    {rows.length} {rows.length === 1 ? 'item' : 'items'} •{' '}
                    <Text component="span" fw={600} c="var(--mantine-color-text)">
                        {formatCurrency(totals.totalRevenue)}
                    </Text>{' '}
                    total • legs re-sum to{' '}
                    <Text component="span" fw={600} c={legsReconcile ? 'var(--mantine-color-text)' : 'red'}>
                        {formatCurrency(legRevenueSum)}
                    </Text>{' '}
                    {legsReconcile ? '✓' : '✕'}
                </Text>
                <Group gap="sm" wrap="nowrap">
                    {readOnly ? (
                        <Button onClick={handleCancel} miw={100}>
                            Close
                        </Button>
                    ) : (
                        <>
                            <Button variant="default" onClick={handleCancel} miw={100}>
                                Cancel
                            </Button>
                            <Button
                                onClick={isEdit ? handleSaveEdit : handleConfirmSplit}
                                leftSection={<Icon lucide={isEdit ? CircleCheck : Split}/>}
                                loading={isSaving}
                                disabled={isEdit && (!hasPendingEdits || !isReasonValid(reason, reasonMode))}
                                miw={140}
                            >
                                {isEdit ? 'Save & close' : 'Confirm & split'}
                            </Button>
                        </>
                    )}
                </Group>
            </Group>
        </DialogShell>
    );
};

export default SplitPricingBreakdownDialog;
