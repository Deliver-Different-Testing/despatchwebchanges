import {Group, SegmentedControl, Stack} from '@mantine/core';
import React, {useState} from 'react';
import {useDriverEarnings, useDriverPayPeriodOverview} from '../../../hooks/useDriverManagementApi';
import {DriverPayPeriodView} from './DriverPayPeriodView';
import {type CourierDailyEarnings, type PaginatedRequest} from '../../../types';
import {driverManagementApi} from '../../../api/driverManagementApi';
import {DollarSign, TrendingUp, Truck, Users} from 'lucide-react';
import {Icon} from '../../../components/common/icon/Icon';
import {DataTable, type DataTableColumn, FilterToolbar, formatMinutes, ListEmptyState, type SortState, StatCard} from './shared';
import type {ShowToastFn} from '../../../services/toastService';
import {formatCurrency} from '../../../utils/currencyUtils';
import {QuerySearchField, RefreshExportActions} from './DriverFilterControls';
import {dataTablePagingProps} from './dataTablePaging';

interface DriverEarningsTabProps {
    showToast: ShowToastFn;
}

const columns: DataTableColumn<CourierDailyEarnings>[] = [
    {key: 'name', label: 'Name', sortable: true, render: (row) => row.name},
    {key: 'minutesLogged', label: 'Hours', sortable: true, width: '120px', align: 'right', render: (row) => formatMinutes(row.minutesLogged)},
    {key: 'deliveries', label: 'Deliveries', sortable: true, width: '110px', align: 'right', render: (row) => row.deliveries},
    {key: 'earnings', label: 'Earnings', sortable: true, width: '110px', align: 'right', render: (row) => formatCurrency(row.earnings)},
    {key: 'hourlyRate', label: 'Hourly rate', sortable: true, width: '110px', align: 'right', render: (row) => `${formatCurrency(row.hourlyRate)}/h`},
];

export const DriverEarningsTab: React.FC<DriverEarningsTabProps> = ({showToast}) => {
    const [query, setQuery] = useState<PaginatedRequest>({
        orderBy: 'name', pageSize: 100, page: 1, searchTerm: '', sortDescending: false,
    });
    const [sort, setSort] = useState<SortState>({column: 'name', direction: 'asc'});
    // "This pay period" is offered only to users holding dw-driver-earnings-status.
    const [view, setView] = useState<'today' | 'payPeriod'>('today');
    const {data: payPeriod} = useDriverPayPeriodOverview();
    const payPeriodAvailable = payPeriod?.available === true;

    const {data, isLoading, isError, refetch} = useDriverEarnings(query);
    const items = isError ? [] : data?.items ?? [];
    const stats = {
        totalEarningsToday: data?.totalEarningsToday ?? 0,
        averageHourlyRate: data?.averageHourlyRate ?? 0,
        totalActiveDrivers: data?.totalActiveDrivers ?? 0,
        totalDeliveriesToday: data?.totalDeliveriesToday ?? 0,
    };

    const handleSortChange = (newSort: SortState) => {
        setSort(newSort);
        setQuery(q => ({...q, orderBy: newSort.column, sortDescending: newSort.direction === 'desc', page: 1}));
    };

    const handleClearFilters = () => setQuery(q => ({...q, searchTerm: '', page: 1}));

    const handleExport = async () => {
        try {
            await driverManagementApi.exportDriverEarningsCsv(query);
        } catch {
            showToast("Couldn't export the data. Try again.", 'error');
        }
    };

    if (payPeriodAvailable && view === 'payPeriod') {
        return (
            <Stack gap={16}>
                <SegmentedControl
                    value={view}
                    onChange={(v) => setView(v as 'today' | 'payPeriod')}
                    data={[{label: 'Today', value: 'today'}, {label: 'This pay period', value: 'payPeriod'}]}
                />
                <DriverPayPeriodView />
            </Stack>
        );
    }

    return (
        <Stack gap={16}>
            {payPeriodAvailable && (
                <SegmentedControl
                    value={view}
                    onChange={(v) => setView(v as 'today' | 'payPeriod')}
                    data={[{label: 'Today', value: 'today'}, {label: 'This pay period', value: 'payPeriod'}]}
                />
            )}
            {/* Stats */}
            <Group gap={16}>
                <StatCard value={formatCurrency(stats.totalEarningsToday)} label="Total earnings today" color="var(--mantine-color-green-6)" icon={<Icon lucide={DollarSign}/>} />
                <StatCard value={formatCurrency(stats.averageHourlyRate)} label="Average hourly rate" color="var(--mantine-color-yellow-6)" icon={<Icon lucide={TrendingUp}/>} />
                <StatCard value={stats.totalActiveDrivers} label="Active drivers" color="var(--mantine-color-cyan-6)" icon={<Icon lucide={Users}/>} />
                <StatCard value={stats.totalDeliveriesToday} label="Total deliveries" color="var(--mantine-primary-color-filled)" icon={<Icon lucide={Truck}/>} />
            </Group>

            {/* Filters */}
            <FilterToolbar actions={<RefreshExportActions onRefresh={() => refetch()} onExport={handleExport}/>}>
                <QuerySearchField query={query} setQuery={setQuery} placeholder="Search earnings…"/>
            </FilterToolbar>

            {/* Table */}
            <DataTable<CourierDailyEarnings>
                totalCount={isError ? 0 : data?.total ?? 0}
                rows={items}
                columns={columns}
                rowKey={(row) => row.courierId}
                isLoading={isLoading}
                sort={sort}
                onSortChange={handleSortChange}
                {...dataTablePagingProps(query, setQuery)}
                emptyContent={
                    <ListEmptyState
                        noun="earnings"
                        isError={isError}
                        onRetry={() => refetch()}
                        isFiltered={!!query.searchTerm}
                        onClearFilters={handleClearFilters}
                        emptyIcon={<Icon lucide={DollarSign}/>}
                        emptyTitle="No earnings data"
                        emptyMessage="No driver earnings recorded yet today."
                    />
                }
            />
        </Stack>
    );
};
