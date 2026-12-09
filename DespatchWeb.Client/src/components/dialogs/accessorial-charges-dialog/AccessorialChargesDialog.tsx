/**
 * Accessorial Charges Dialog
 *
 * Two-section layout:
 *  1. Applied Charges — table of charges already on the job, editable + deletable
 *  2. Add Charges     — table of available charges with checkboxes; bulk-add button
 */

import React, {useMemo} from 'react';
import {formatCurrencyOrDash as formatCurrency} from '../../../utils/currencyUtils';
import {ActionIcon, Box, Button, Divider, Group, Loader, Stack, Tabs} from '@mantine/core';
import {ReceiptText, RefreshCw, WandSparkles} from 'lucide-react';
import type {AccessorialChargesDialogProps, PortionJobInfo} from './types';
import {isNzSession} from '../../../api/session';
import {DialogShell, DialogHeader, dialogContentBg, dialogSize, headerOnColor} from '../shared/mantine';
import {Icon} from '../../common/icon/Icon';
import {usePricingReasonMode} from '../../../hooks/usePricingReasonMode';
import {useAccessorialChargesState} from './useAccessorialChargesState';
import {useAccessorialPercentages} from './useAccessorialPercentages';
import {useAccessorialChargesLoader} from './useAccessorialChargesLoader';
import {useAccessorialChargeActions} from './useAccessorialChargeActions';
import {PricingAssistPanel} from './PricingAssistPanel';
import {AppliedChargesSection} from './AppliedChargesSection';
import {AvailableChargesSection} from './AvailableChargesSection';
import {ReasonPromptDialog} from './ReasonPromptDialog';

export const AccessorialChargesDialog: React.FC<AccessorialChargesDialogProps> = ({
    open,
    onClose,
    job,
    showToast,
}) => {
    const reasonMode = usePricingReasonMode();
    // Driver pay on accessorials doesn't apply to NZ (NZ pays the courier a % of the whole job).
    const isNzTenant = isNzSession();

    const state = useAccessorialChargesState(job, showToast);
    const percentages = useAccessorialPercentages(state);
    const loader = useAccessorialChargesLoader(state, percentages, open, job);
    const actions = useAccessorialChargeActions(state, loader, reasonMode);
    const {
        availableCharges, appliedCharges, appliedRowState, selectedIds, availableInputMap, availableNotesMap,
        missingInputIds, isLoadingAvailable, isLoadingApplied, isAddingCharges, isReapplyingRules,
        reasonPrompt, reasonText, setReasonText, setReasonPrompt, activePortionJobId, pricingResult,
    } = state;
    const {handleRefresh, handleReapplyRules, handlePortionTabClick, handleSuggestCharges, isSuggesting, handleAddSelected, confirmReasonPrompt} = actions;

    // ── Computed values ───────────────────────────────────────────────────────

    const selectedTotal = useMemo((): number => {
        return availableCharges
            .filter(c => selectedIds.has(c.accessorialChargeId))
            .reduce((sum, c) => {
                if (c.chargeType === 'flat') return sum + (c.baseRate ?? 0);
                return sum;
            }, 0);
    }, [availableCharges, selectedIds]);

    const portionJobs = job?.portionJobs ?? [];
    const isLoading = isLoadingAvailable || isLoadingApplied;

    // ── Render ────────────────────────────────────────────────────────────────

    return (
        <DialogShell
            opened={open}
            onClose={onClose}
            size={dialogSize.lg}
            label="Accessorial charges"
        >
            {/* Header — the refresh action sits alongside the standard close */}
            <DialogHeader
                icon={<Icon lucide={ReceiptText}/>}
                title="Accessorial charges"
                subtitle="Manage additional charges for this job"
                onClose={onClose}
                actions={
                    <Group gap="xs" wrap="nowrap">
                        <Button
                            variant="subtle"
                            size="compact-sm"
                            onClick={() => void handleReapplyRules()}
                            loading={isReapplyingRules}
                            disabled={isLoading || isAddingCharges}
                            leftSection={<Icon lucide={WandSparkles}/>}
                            style={{color: headerOnColor()}}
                        >
                            Re-apply rules
                        </Button>
                        <ActionIcon
                            variant="subtle"
                            onClick={handleRefresh}
                            disabled={isLoading || isAddingCharges}
                            aria-label="Refresh"
                            style={{color: headerOnColor()}}
                        >
                            <Icon lucide={RefreshCw}/>
                        </ActionIcon>
                    </Group>
                }
            />
            {/* Portion job tabs */}
            {portionJobs.length > 0 && (
                <Tabs
                    value={activePortionJobId === null ? null : String(activePortionJobId)}
                    onChange={(value) => value && handlePortionTabClick(Number(value))}
                    variant="default"
                >
                    <Tabs.List grow>
                        {portionJobs.map((portion: PortionJobInfo) => (
                            <Tabs.Tab
                                key={portion.jobId}
                                value={String(portion.jobId)}
                                disabled={isLoadingAvailable || isLoadingApplied}
                                fw={600}
                            >
                                {portion.label}
                            </Tabs.Tab>
                        ))}
                    </Tabs.List>
                </Tabs>
            )}
            <Box p="lg" style={{backgroundColor: dialogContentBg}}>
                {isLoading ? (
                    <Group justify="center" py={64}>
                        <Loader size={40} role="progressbar" aria-label="Loading charges"/>
                    </Group>
                ) : (
                    <Stack gap="lg">
                        <PricingAssistPanel pricingResult={pricingResult} isSuggesting={isSuggesting} onSuggest={handleSuggestCharges}/>

                        <AppliedChargesSection
                            appliedCharges={appliedCharges}
                            appliedRowState={appliedRowState}
                            isNzTenant={isNzTenant}
                            recalculate={percentages.recalculate}
                            setRowField={actions.setRowField}
                            handleAppliedInputBlur={actions.handleAppliedInputBlur}
                            requestSaveRow={actions.requestSaveRow}
                            requestDeleteRow={actions.requestDeleteRow}
                        />

                        <Divider />

                        <AvailableChargesSection
                            availableCharges={availableCharges}
                            selectedIds={selectedIds}
                            availableInputMap={availableInputMap}
                            availableNotesMap={availableNotesMap}
                            missingInputIds={missingInputIds}
                            isAddingCharges={isAddingCharges}
                            getPercentageCalculationNote={percentages.getPercentageCalculationNote}
                            handleToggleAvailable={actions.handleToggleAvailable}
                            handleAvailableInputChange={actions.handleAvailableInputChange}
                            handleAvailableInputBlur={actions.handleAvailableInputBlur}
                            handleAvailableNoteChange={actions.handleAvailableNoteChange}
                        />
                    </Stack>
                )}
            </Box>
            {/* Actions */}
            {!isLoading && (
                <Group
                    justify="flex-end"
                    gap="sm"
                    px="lg"
                    py="md"
                    style={{
                        backgroundColor: 'var(--dd-surface-container-high)',
                        borderTop: '1px solid var(--mantine-color-gray-3)',
                    }}
                >
                    <Button onClick={onClose} variant="default">
                        Close
                    </Button>
                    {selectedIds.size > 0 && (
                        <Button
                            onClick={() => void handleAddSelected()}
                            disabled={isAddingCharges}
                            loading={isAddingCharges}
                        >
                            {isAddingCharges
                                ? 'Adding…'
                                : `Add selected charges${selectedTotal > 0 ? ` (${formatCurrency(selectedTotal)})` : ''}`}
                        </Button>
                    )}
                </Group>
            )}
            <ReasonPromptDialog
                reasonPrompt={reasonPrompt}
                reasonText={reasonText}
                reasonMode={reasonMode}
                onReasonTextChange={setReasonText}
                onCancel={() => setReasonPrompt(null)}
                onConfirm={confirmReasonPrompt}
            />
        </DialogShell>
    );
};

export default AccessorialChargesDialog;
