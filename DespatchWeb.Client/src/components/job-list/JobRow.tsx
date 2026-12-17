import React, {useCallback, useMemo} from 'react';
import {Box, Group, Tooltip} from '@mantine/core';
import type {DensityMode, DispatchJob} from '../../types/dispatchJob';
import type {EffectiveAddressFormat} from './addressFormatPreferences';
import type {ColumnDef} from './jobListColumns';
import {INDICATORS, renderLegendMarker} from './jobListIndicators';
import classes from './JobListTable.module.css';
import {alignClass, getRowVariant} from './jobListTableHelpers';
import {speedColourStyle} from './speedColours';
import {MemoizedCellContent} from './JobListCellContent';

// ── Job Row ──────────────────────────────────────────────────────────

interface JobRowProps {
    job: DispatchJob;
    isSelected: boolean;
    isRelated: boolean;
    isMultiSelected: boolean;
    isNew: boolean;
    isDispatched: boolean;
    columns: ColumnDef[];
    densityMode: DensityMode;
    isUsCustomer?: boolean;
    addressFormat?: EffectiveAddressFormat;
    appPage?: number;
    onClick: (job: DispatchJob, event: React.MouseEvent) => void;
    onContextMenu: (job: DispatchJob, event: React.MouseEvent) => void;
    onJobDispatch?: (job: DispatchJob, courierId: number, courierName: string) => void;
    loggedInCouriersOnly?: boolean;
    speedColour?: string;
}

export const JobRow: React.FC<JobRowProps> = React.memo(({
                                                      job,
                                                      isSelected,
                                                      isRelated,
                                                      isMultiSelected,
                                                      isNew,
                                                      isDispatched,
                                                      columns,
                                                      densityMode,
                                                      isUsCustomer,
                                                      addressFormat,
                                                      appPage,
                                                      onClick,
                                                      onContextMenu,
                                                      onJobDispatch,
                                                      loggedInCouriersOnly,
                                                      speedColour,
                                                  }) => {
    const handleClick = useCallback(
        (e: React.MouseEvent) => onClick(job, e),
        [job, onClick],
    );
    const handleContextMenu = useCallback(
        (e: React.MouseEvent) => {
            e.preventDefault();
            e.stopPropagation();
            onContextMenu(job, e);
        },
        [job, onContextMenu],
    );

    const isUltraDense = densityMode === 'ultra-dense';

    const variant = useMemo(
        () => getRowVariant(job, isSelected, isRelated, speedColour),
        [isSelected, isRelated, job, speedColour],
    );

    return (
        <tr
            className={classes.row}
            data-variant={variant}
            style={variant === 'speed' ? speedColourStyle(speedColour) : undefined}
            data-multiselected={isMultiSelected || undefined}
            data-unread={!job.hasBeenRead || undefined}
            data-new={isNew || undefined}
            data-dispatched={isDispatched || undefined}
            aria-selected={isSelected}
            onClick={handleClick}
            onContextMenu={handleContextMenu}
        >
            {columns.map((col, colIndex) => (
                <td
                    key={col.key}
                    className={alignClass(col.align, classes.cellRight, classes.cellCenter)}
                >
                    {isRelated && !isSelected && colIndex === 0 ? (
                        <Group gap={4} wrap="nowrap">
                            <Tooltip label={INDICATORS.related.label} withArrow>
                                <Box component="span" style={{display: 'inline-flex', flexShrink: 0}}>
                                    {renderLegendMarker(INDICATORS.related.marker)}
                                </Box>
                            </Tooltip>
                            <MemoizedCellContent col={col.key} job={job} isUltraDense={isUltraDense}
                                                 isUsCustomer={isUsCustomer} addressFormat={addressFormat}
                                                 appPage={appPage}
                                                 onJobDispatch={onJobDispatch}
                                                 loggedInCouriersOnly={loggedInCouriersOnly}/>
                        </Group>
                    ) : (
                        <MemoizedCellContent col={col.key} job={job} isUltraDense={isUltraDense}
                                             isUsCustomer={isUsCustomer} addressFormat={addressFormat}
                                             appPage={appPage} onJobDispatch={onJobDispatch}
                                             loggedInCouriersOnly={loggedInCouriersOnly}/>
                    )}
                </td>
            ))}
        </tr>
    );
});
