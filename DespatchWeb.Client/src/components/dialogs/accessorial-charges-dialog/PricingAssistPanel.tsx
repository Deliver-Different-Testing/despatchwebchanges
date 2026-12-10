import React from 'react';
import {Alert, Box, Group, Text} from '@mantine/core';
import {formatCurrencyOrDash as formatCurrency} from '../../../utils/currencyUtils';
import {AiDraftButton} from '../../common/ai-draft-button/mantine/AiDraftButton';
import type {PricingAnalysisResponse} from '../../../types/ai';

interface PricingAssistPanelProps {
    pricingResult: PricingAnalysisResponse | null;
    isSuggesting: boolean;
    onSuggest: () => Promise<void>;
}

export const PricingAssistPanel: React.FC<PricingAssistPanelProps> = ({pricingResult, isSuggesting, onSuggest}) => (
        <Box>
            <Group gap="xs" wrap="nowrap" mb={pricingResult ? 'xs' : 0}>
                <AiDraftButton onClick={onSuggest} isDrafting={isSuggesting} label="Suggest charges" />
                <Text size="xs" c="dimmed">
                    Auto-Mate reviews this job&apos;s notes &amp; flags and checks the price.
                </Text>
            </Group>
            {pricingResult?.anomaly?.isOutlier && (
                <Alert color="orange" mb="xs">
                    Charged {formatCurrency(pricingResult.anomaly.storedCharge)} but a re-rate gives{' '}
                    {formatCurrency(pricingResult.anomaly.recomputedRate)} ({pricingResult.anomaly.deltaPercent > 0 ? '+' : ''}
                    {pricingResult.anomaly.deltaPercent}%) — review before invoicing.
                </Alert>
            )}
            {pricingResult && pricingResult.suggestions.length > 0 && (
                <Alert color="reflex">
                    Suggested {pricingResult.suggestions.length} charge{pricingResult.suggestions.length === 1 ? "" : "s"}, pre-selected below for review:{' '}
                    {pricingResult.suggestions.map(s => s.name).join(', ')}
                </Alert>
            )}
            {pricingResult?.incomplete && (
                <Alert color="orange">Couldn't analyse this job. Try again.</Alert>
            )}
            {pricingResult && !pricingResult.incomplete && pricingResult.suggestions.length === 0 && !pricingResult.anomaly?.isOutlier && (
                <Alert color="green">No additional charges or pricing issues detected.</Alert>
            )}
        </Box>
);
