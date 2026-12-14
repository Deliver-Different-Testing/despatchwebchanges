import React, {useCallback, useEffect, useRef} from 'react';

import {Box, Group, Text} from '@mantine/core';
import {useDisclosure} from '@mantine/hooks';
import {UserPlus, UserSearch} from 'lucide-react';

import {Icon} from '../common/icon/Icon';

import {ActionButton, ACTION_BUTTON_COMPACT_GLYPH_SIZE} from '../common/action-button';
import {SearchSelect} from '../common/search-select/SearchSelect';
import type {DispatchJob} from '../../types/dispatchJob';

import type {CourierSuggestion} from '../../types/afterhours';
import {searchActiveCouriersExtended} from '../../api/courierApi';
import {normaliseCourierSearchTerm} from '../../pages/job-search/lib/searchCriteria';







import {ASSIGN_FILL_STYLE, PartnerSubLine, getCourierCode, getCourierName, hasAssignedCourier} from './jobListTableHelpers';

// ── Courier Cell (Inline Assignment) ─────────────────────────────────

interface CourierOption {
    id: number;
    text: string;
}

interface CourierCellProps {
    job: DispatchJob;
    isUsCustomer?: boolean;
    onDispatch?: (job: DispatchJob, courierId: number, courierName: string) => void;
    allowDispatch: boolean;
    loggedInCouriersOnly?: boolean;
}

export const CourierCell: React.FC<CourierCellProps> = React.memo(({
                                                                job,
                                                                isUsCustomer,
                                                                onDispatch,
                                                                allowDispatch,
                                                                loggedInCouriersOnly
                                                            }) => {
    const [showSearch, {open: openSearch, close: closeSearch}] = useDisclosure(false);
    const assignRef = useRef<HTMLButtonElement>(null);
    const restoreFocusRef = useRef(false);

    const handleAssignClick = useCallback((e: React.MouseEvent) => {
        e.stopPropagation(); // Don't trigger row click
        openSearch();
    }, [openSearch]);

    // Cancelling with the keyboard has to hand the keyboard back: the button
    // only exists once the picker is gone, so the focus move waits for the swap.
    useEffect(() => {
        if (showSearch || !restoreFocusRef.current) return;
        restoreFocusRef.current = false;
        assignRef.current?.focus();
    }, [showSearch]);

    /**
     * Numeric input is treated as a courier code, so results are narrowed to
     * codes that actually start with what was typed — the server matches the
     * term anywhere in the label, which for a number is almost never what the
     * dispatcher meant.
     */
    const searchCouriers = useCallback(async (term: string, options?: {signal?: AbortSignal}): Promise<CourierOption[]> => {
        const isDg = (job.dgClass ?? 0) > 0;
        const results = await searchActiveCouriersExtended(term, {
            dgOnly: isDg || undefined,
            loggedInOnly: loggedInCouriersOnly || undefined,
            signal: options?.signal,
        });

        let filtered: CourierSuggestion[] = results;
        const typedCode = normaliseCourierSearchTerm(term);
        if (/^\d+$/.test(typedCode)) {
            const byCode = results.filter((r) => (r.code ?? r.text.split(/[\s(]/)[0] ?? '').startsWith(typedCode));
            if (byCode.length > 0) filtered = byCode;
        }
        return filtered.map((r) => ({id: r.id, text: r.text}));
    }, [job.dgClass, loggedInCouriersOnly]);

    /**
     * Abandoning the picker puts the cell back to its Assign button. React's
     * `onBlur` is `focusout`, so it catches a click anywhere else on the page;
     * the containment check keeps focus moves *inside* the cell from closing it.
     * Picking an option does not blur the input — Mantine's Combobox suppresses
     * that so the click can land — so this never races the selection.
     */
    const handleSearchBlur = useCallback((e: React.FocusEvent<HTMLDivElement>) => {
        if (e.currentTarget.contains(e.relatedTarget as Node | null)) return;
        closeSearch();
    }, [closeSearch]);

    const handleSearchKeyDown = useCallback((e: React.KeyboardEvent) => {
        if (e.key !== 'Escape') return;
        e.stopPropagation(); // The row and the page both listen for Escape.
        restoreFocusRef.current = true;
        closeSearch();
    }, [closeSearch]);

    const handleSelect = useCallback((option: CourierOption | null) => {
        if (option && onDispatch) {
            onDispatch(job, option.id, option.text);
            closeSearch();
        }
    }, [job, onDispatch, closeSearch]);

    // State 1: Courier already assigned → show courier info
    if (hasAssignedCourier(job)) {
        if (isUsCustomer) {
            return (
                <>
                    <Text fz="inherit" truncate>
                        {getCourierName(job)}
                    </Text>
                    {getCourierCode(job) && (
                        <Text size="xs" c="dimmed" lh={1.2} truncate>
                            {getCourierCode(job)}
                        </Text>
                    )}
                    <PartnerSubLine job={job}/>
                </>
            );
        }
        const code = getCourierCode(job);
        const name = getCourierName(job);
        const display = code && name ? `${code} - ${name}` : (name || code);
        return (
            <>
                <Text fz="inherit" truncate>
                    {display}
                </Text>
                <PartnerSubLine job={job}/>
            </>
        );
    }

    // Flight/agent assignment → don't show Assign button
    if (job.assignedFlight || job.assignedAgent) return null;

    // Dispatch not allowed → nothing
    if (!allowDispatch) return null;

    // State 2: Search active → object-valued picker
    if (showSearch) {
        return (
            <Box onClick={(e) => e.stopPropagation()} onBlur={handleSearchBlur} onKeyDown={handleSearchKeyDown}>
                <SearchSelect<CourierOption>
                    aria-label="Search courier"
                    placeholder="Search couriers…"
                    autoFocus
                    value={null}
                    onChange={handleSelect}
                    search={searchCouriers}
                    getOptionKey={(option) => option.id}
                    getOptionLabel={(option) => option.text}
                    minSearchLength={1}
                    renderOption={(option) => (
                        <Group gap={4} wrap="nowrap">
                            <Icon lucide={UserSearch} size={16} color="var(--mantine-color-dimmed)"/>
                            <Text size="xs" truncate>{option.text}</Text>
                        </Group>
                    )}
                />
            </Box>
        );
    }

    // State 3: No courier → "Assign" button. The wrapper is the hit target and
    // fills the cell (see ASSIGN_FILL_STYLE); the chip itself only hugs its
    // icon and label so it doesn't read as an oversized control.
    return (
        <Box style={ASSIGN_FILL_STYLE} onClick={handleAssignClick}>
            <ActionButton
                ref={assignRef}
                size="compact"
                leftSection={<Icon lucide={UserPlus} size={ACTION_BUTTON_COMPACT_GLYPH_SIZE}/>}
            >
                Assign
            </ActionButton>
        </Box>
    );
});
