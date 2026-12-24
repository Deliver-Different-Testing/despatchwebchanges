/**
 * The card text and the field behind every value, for both builders. This file is the wiring
 * list: each entry names the property the page already holds and the table and column behind it.
 * Names were read from the source at the commits in SOURCES.md (entity classes, JobMappings.Core.cs,
 * JobLegRole.cs, ChainBuilder.tsx and the migrations). Nothing here is sample data.
 */
import type {IJob} from '../../JobDetails.types';
import {resolvedStatusLabel, resolvedStatusTone, type StatusTone} from '../../../../../utils/jobStatus';
import type {BadgeKind, CardFace, FieldMap, LegKind, StopKind, Vehicle} from './chainModel';
import type {CollectionLeg, DeliveryLeg, LinehaulLeg, ScheduleLookups} from './scheduleTypes';

type P = FieldMap['presence'];
const f = (label: string, value: string | undefined | null, api: string, db: string, presence: P, o: Partial<FieldMap> = {}): FieldMap =>
    ({label, value: value?.toString().trim() || undefined, api, db, presence, ...o});

const clean = (s: string | undefined | null) => (s?.trim() ? s.trim() : undefined);

// ── Jobs ────────────────────────────────────────────────────────────

/** Which drawing a road leg gets. Read from the job's vehicle name; nothing else is guessed. */
export function vehicleOfJob(job: IJob, kind: LegKind): Vehicle {
    const name = `${job.size?.text ?? ''} ${job.vehicle?.text ?? ''}`.toLowerCase();
    if (/truck|pallet|tonne|ton\b/.test(name)) return 'truck';
    if (/van/.test(name)) return 'van';
    if (/car|bike|pedal|sedan/.test(name)) return 'car';
    if (job.truck) return 'truck';
    return kind === 'linehaul' || kind === 'agent' ? 'truck' : 'van';
}

const LEG_TITLE: Record<LegKind, string> = {
    collection: 'Collection',
    linehaul: 'Line haul',
    flight: 'Flight',
    delivery: 'Delivery',
    direct: 'Pickup and delivery',
    agent: 'Line haul',
};

const KIND_RULE = 'Job number ending LHP = collection, LH + a number = line haul, DEL = delivery (JobLegRole.cs). A job with no legs = pickup and delivery. No column stores this.';

export function jobLegCard(job: IJob, kind: LegKind): {face: CardFace; fields: FieldMap[]; vehicle: Vehicle; partner?: string; items: number; tone: StatusTone; statusLabel: string} {
    const tone = resolvedStatusTone(job);
    const statusLabel = resolvedStatusLabel(job);
    const isFlight = kind === 'flight';
    const vehicle = vehicleOfJob(job, kind);
    const vehicleName = clean(job.size?.text) ?? clean(job.vehicle?.text);
    const service = clean(job.speedName);
    const flightNo = clean(job.assignedFlight?.flightNumber);
    const partner = clean(job.assignedAgent?.agentName);
    const driver = clean(job.courierData?.courierName) ?? clean(job.courier);
    const fields: FieldMap[] = [
        f('Kind', LEG_TITLE[kind], 'IJob.jobNo', 'tucJob.ucjbNumber', 'always', {onCard: true, rule: KIND_RULE}),
        f('Service', service, 'IJob.speedName', 'tucJob.ucjbSpeed → tucJobType.ucjtName', 'always',
            {onCard: !isFlight || !flightNo, rule: 'The second line of every moving card.'}),
    ];
    if (isFlight) {
        fields.push(
            f('Is a flight', 'Yes', 'IJob.isFlightJob', 'tucJob.ucjbSpeed → tucJobType.GroupingId = Flight (5 on NZ tenants, 2 on US: UrgentSpeedGrouping / SpeedGrouping)', 'always',
                {onCard: true, rule: 'Decides the plane drawing. Set by the service, not typed on the job.'}),
            f('Flight number', flightNo, 'IJob.assignedFlight.flightNumber', 'tucJobNationwide.ucnwFlightNo where ucnwJobId = the job (first leg)', 'optional',
                {onCard: !!flightNo, ifBlank: 'Flight not assigned yet (card shows the service name)'}),
        );
    } else {
        fields.push(f('Vehicle', vehicleName, 'IJob.size.text', 'tucJob.ucjbSize → VehicleSize.VehicleName', 'optional',
            {onCard: true, rule: 'Picks the drawing only: truck, van or car. Falls back to the tucJob.Truck / ucjbVan flags.', ifBlank: `No vehicle set (drawn as a ${vehicle})`}));
    }
    fields.push(
        f('Driver', driver, 'IJob.courierData.courierName', 'tucJob.ucjbCourierId → tucCourier.uccrName + uccrSurname', 'optional', {ifBlank: 'Not assigned yet'}),
        f('Partner carrier', partner, 'IJob.assignedAgent.agentName', 'tucJob.AgentID → tucAgents.ucagName', 'optional',
            {onCard: !!partner, rule: 'When set, the card gets the small partner mark. IJob.isAgentJob is not used: it is true for most non-flight services.', ifBlank: 'None'}),
        f('Items', String(job.items ?? 0), 'IJob.items', 'count of tucJobItem rows on the job (parent\'s rows when the leg has none), ItemStatus 0 only', 'always',
            {onCard: true, rule: 'Flagged lines (not picked up / not for delivery) are not counted.'}),
        f('Status', clean(statusLabel), 'resolvedStatusLabel(IJob)', 'tucJob.ucjbStatus → tucJobStatus.ucjsName', 'always', {rule: 'The same words as the status pill in the job header.'}),
        f('Colour', {void: 'Red (void)', done: 'Green (completed)', dispatched: 'Blue (dispatched, on its way)', pending: 'Grey (not due yet)'}[tone],
            'resolvedStatusTone(IJob.resolvedStatusId)', 'tucJob.ucjbStatus and ucjbVoid, resolved by the server into one status id', 'always',
            {onCard: true, rule: 'The same rule and colours as the job header pill (utils/jobStatus.ts, JobDetailHeader.tsx). Completed, Undeliverable and Assuming completed = green. Void = red. Dispatched to Out for delivery = blue. Everything else = grey (the header pill uses orange; this picture uses grey). There is no Cancelled status in the list: Void is the cancel.'}),
        f('Job number', clean(job.jobNo), 'IJob.jobNo', 'tucJob.ucjbNumber', 'always'),
    );
    return {
        face: {title: LEG_TITLE[kind], line: (isFlight ? flightNo : undefined) ?? service ?? 'Service not set'},
        fields, vehicle, partner, items: job.items ?? 0, tone, statusLabel,
    };
}

const STOP_TITLE: Record<StopKind, string> = {pickup: 'Pickup', depot: 'Depot', airport: 'Depot', delivery: 'Delivery'};

/** side = which end of `job` this stop is. */
export function jobStopCard(job: IJob, side: 'from' | 'to', kind: StopKind): {face: CardFace; fields: FieldMap[]} {
    const from = side === 'from';
    const a = from ? job.pickupAddress : job.deliveryAddress;
    const P_ = from ? 'Pickup' : 'Delivery';
    const suburb = clean(a?.addressLine5) ?? clean(from ? job.fromSuburbName : job.toSuburbName);
    const name = clean(a?.addressLine1);
    const address = clean(from ? job.fromAddress : job.toAddress);
    const suburbField = f('Suburb', suburb, `IJob.${from ? 'pickup' : 'delivery'}Address.addressLine5`,
        `tucJob.${P_}AddressLine5 (suburb id: tucJob.${from ? 'ucjbFrom' : 'ucjbTo'} → tucSuburb.ucsuName)`, 'optional',
        {onCard: kind === 'pickup' || kind === 'delivery', ifBlank: 'Suburb not set',
            rule: 'The most dependable address part: it comes from the address picker, not free typing. The table does not force it, so a blank shows "Suburb not set".'});

    if (kind === 'depot' || kind === 'airport') {
        const air = kind === 'airport';
        return {
            face: {title: 'Depot', line: name ?? suburb ?? 'Depot'},
            fields: [
                f('Kind', air ? 'Depot (airport)' : 'Depot', 'IJob.jobNo of the legs either side', 'tucJob.ucjbNumber', 'always',
                    {onCard: true, rule: `Every hand-over between two legs is a depot.${air ? ' Drawn as an airport because a flight leg touches it (IJob.isFlightJob).' : ''}`}),
                f('Depot', name, `lab: IJob.${from ? 'pickup' : 'delivery'}Address.addressLine1. Production: depot name by id`,
                    air ? `tucJob.${from ? 'From' : 'To'}AirportId → tblAirport.Name (AirportCode)` : 'tucJob.DepotId → tblBulkRegion.Name', 'new',
                    {onCard: true, rule: 'Looked up by id, never typed. Job Details gets the address today, not the depot name: one field to add to the job read.'}),
                suburbField,
            ],
        };
    }
    return {
        face: {title: STOP_TITLE[kind], line: suburb ?? 'Suburb not set'},
        fields: [
            f('Kind', STOP_TITLE[kind], 'position in the job family', 'tucJob.ParentID / RootParentId', 'always',
                {onCard: true, rule: from ? 'The start of the first leg.' : 'The end of the last leg.'}),
            suburbField,
            f('Name', name, `IJob.${from ? 'pickup' : 'delivery'}Address.addressLine1`, `tucJob.${P_}AddressLine1`, 'optional',
                {rule: 'Typed by whoever booked, so it is never on the card face.', ifBlank: 'Not entered'}),
            f('Address', address, `IJob.${from ? 'from' : 'to'}Address`, `tucJob.${from ? 'ucjbFromAddr' : 'ucjbToAddr'}`, 'optional', {ifBlank: 'Not entered'}),
            f('Postcode', clean(from ? job.fromPostCode : job.toPostCode), `IJob.${from ? 'from' : 'to'}PostCode`, `tucJob.${P_}AddressLine7`, 'optional', {ifBlank: 'Not entered'}),
        ],
    };
}

// ── Schedules ───────────────────────────────────────────────────────

const days = (w: number[] | null) => {
    const d = w ?? [1, 1, 1, 1, 1, 0, 0];
    return ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'].filter((_, i) => d[i] === 1).join(' ') || 'No days';
};
const mins = (m: number) => (m >= 60 ? `${Math.floor(m / 60)} h${m % 60 ? ` ${m % 60} min` : ''}` : `${m} min`);
const BASE_ZONES = 'Depot base zones';

export function scheduleLinehaulCard(leg: LinehaulLeg, look: ScheduleLookups): {face: CardFace; fields: FieldMap[]; partner?: string} {
    const run = leg.linehaulRunId !== null ? look.runs[leg.linehaulRunId] : undefined;
    const flight = run?.mode === 'flight';
    const partner = run?.mode === 'agent' ? clean(run.carrier) : undefined;
    const name = clean(leg.name) ?? clean(run?.name);
    const depot = (id: number | null) => (id !== null ? look.depots[id]?.name : undefined);
    return {
        face: {title: flight ? 'Flight' : 'Line haul', line: name ?? 'Run not set'},
        partner,
        fields: [
            f('Kind', flight ? 'Flight' : 'Line haul', 'linehaulRuns[].mode (to add to the editor lookup)', 'tblbulkLinehaulRun.Mode (1 = road, 2 = flight)', 'new',
                {onCard: true, rule: 'Mode 2 draws the plane. The column exists and is never null; the schedule editor just does not load it yet.'}),
            f('Run', name, 'Leg.name, else linehaulRuns[].runName', 'tblBulkScheduleLinehaul.Name, else LinehaulRunId → tblbulkLinehaulRun.RunName', 'always',
                {onCard: true, ifBlank: 'Run not set'}),
            f('From depot', depot(leg.fromDepotId), 'Leg.fromDepotId → depots[].name', 'tblBulkScheduleLinehaul.FromDepotId → tblBulkRegion.Name', 'always'),
            f('To depot', depot(leg.toDepotId), 'Leg.toDepotId → depots[].name', 'tblBulkScheduleLinehaul.ToDepotId → tblBulkRegion.Name', 'always'),
            f('Service', leg.speedId !== null ? look.speeds[leg.speedId] : undefined, 'Leg.speedId → speeds[].name', 'tblBulkScheduleLinehaul.SpeedId → tucJobType.ucjtName', 'optional', {ifBlank: 'Not set'}),
            f('Runs on', days(leg.weekDay), 'Leg.weekDay', 'tblBulkScheduleLinehaul.WeekDay', 'always', {rule: 'Blank in the table means Monday to Friday, as in the editor.'}),
            f('Transit', mins(leg.transitMinutes), 'Leg.transitMinutes', 'tblBulkScheduleLinehaul.Minutes', 'always'),
            f('Day', leg.dayOffset ? `Arrives ${leg.dayOffset} day${leg.dayOffset === 1 ? '' : 's'} later` : 'Same day', 'Leg.dayOffset', 'tblBulkScheduleLinehaul.DepartureAdvanceDays', 'always'),
            f('Leaves', clean(run?.departs), 'linehaulRuns[].despatchTime (to add)', 'tblbulkLinehaulRun.DespatchTime', 'optional', {ifBlank: 'No time set on the run'}),
            f('Partner carrier', partner, 'linehaulRuns[].defaultAgent (to add)', 'tblbulkLinehaulRun.DefaultAgentId → tucAgents.ucagName', 'optional',
                {onCard: !!partner, ifBlank: 'None', rule: 'When set, the card gets the small partner mark.'}),
            f('Vehicle', undefined, 'none', 'none: a run stores no vehicle', 'optional', {ifBlank: 'Not stored on a schedule. Drawn as a truck; a job shows its own vehicle.'}),
        ],
    };
}

export function scheduleLocalLegCard(leg: CollectionLeg | DeliveryLeg, look: ScheduleLookups): {face: CardFace; fields: FieldMap[]} {
    const title = leg.type === 'collection' ? 'Collection' : 'Delivery';
    const service = leg.speedId !== null ? look.speeds[leg.speedId] : undefined;
    return {
        face: {title, line: service ?? 'Service not set'},
        fields: [
            f('Kind', title, 'Leg.type', leg.type === 'collection' ? 'tblBulkRunSchedule.BookPickup / PickupRatingSpeed set' : 'tblBulkRunSchedule day row', 'always',
                {onCard: true, rule: 'No leg-type column exists: the kind is which columns hold the leg.'}),
            f('Service', service, 'Leg.speedId → speeds[].name',
                `tblBulkRunSchedule.${leg.type === 'collection' ? 'PickupRatingSpeed' : 'SpeedId'} → tucJobType.ucjtName`, 'optional', {onCard: true, ifBlank: 'Service not set'}),
            f('Vehicle', undefined, 'none', 'none: a schedule stores no vehicle', 'optional', {ifBlank: 'Not stored on a schedule. Drawn as a van; a job shows its own vehicle.'}),
        ],
    };
}

/** The open end of a template: an area, never one address. */
export function scheduleAreaCard(leg: CollectionLeg | DeliveryLeg, look: ScheduleLookups): {face: CardFace; fields: FieldMap[]} {
    const pickup = leg.type === 'collection';
    const group = leg.postcodeGroupId !== null ? look.deliveryAreas[leg.postcodeGroupId] : undefined;
    const fields: FieldMap[] = [
        f('Kind', pickup ? 'Pickup area' : 'Delivery area', 'Leg.type', `the schedule's ${leg.type} leg`, 'always',
            {onCard: true, rule: 'A schedule is a template: this end is any address in the area, so no address is shown.'}),
        f('Zone group', group ?? BASE_ZONES, 'Leg.postcodeGroupId → postcodeGroups[].name',
            `tblBulkRunSchedule.${pickup ? 'PickupPostcodeGroupId' : 'PostcodeGroupId'} → zone group name`, 'always',
            {onCard: true, rule: `No group chosen = "${BASE_ZONES}", the editor's own wording.`}),
        f('Zones', leg.zones.length ? leg.zones.join(', ') : undefined, 'Leg.zones', `${pickup ? 'BulkPickupZoneSchedule' : 'BulkZoneSchedule'}.Zone (ScheduleId = the day row)`, 'optional', {ifBlank: 'All zones in the group'}),
    ];
    if (leg.type === 'delivery') {
        fields.push(f('Delivered from', look.depots[leg.regionId]?.name, 'Leg.regionId → depots[].name', 'tblBulkRunSchedule.Region → tblBulkRegion.Name', 'always'));
    }
    return {face: {title: pickup ? 'Pickup area' : 'Delivery area', line: group ?? BASE_ZONES}, fields};
}

export function scheduleDepotCard(name: string | undefined, airport: boolean): {face: CardFace; fields: FieldMap[]} {
    return {
        face: {title: 'Depot', line: name ?? 'Depot not chosen'},
        fields: [
            f('Kind', airport ? 'Depot (airport)' : 'Depot', 'Leg.type = depot, or a line haul leg\'s from / to depot', 'tblBulkRegion', 'always',
                {onCard: true, rule: airport ? 'Drawn as an airport because a flight run (Mode 2) touches it. There is no airport flag on a depot.' : undefined}),
            f('Depot', name, 'Leg.depotId / fromDepotId / toDepotId → depots[].name',
                'tblBulkRunSchedule.PickupDepotId, tblBulkScheduleLinehaul.FromDepotId / ToDepotId → tblBulkRegion.Name', 'always',
                {onCard: true, ifBlank: 'Depot not chosen', rule: 'A missing line haul depot is saved as 0, not null: treat 0 as "not chosen".'}),
        ],
    };
}

export function scheduleClientAddressCard(direct: boolean): {face: CardFace; fields: FieldMap[]} {
    return {
        face: {title: 'Pickup', line: direct ? 'Direct from sender' : 'Client address'},
        fields: [
            f('Kind', 'Pickup', 'first depot Leg.clientAddress / Leg.directOrigin', 'tblBulkRunScheduleHeader.OriginType (depot / client / direct)', 'always',
                {onCard: true, rule: 'The origin is the client\'s own address on each job, so the template shows the words, not an address.'}),
        ],
    };
}

// ── Marks ───────────────────────────────────────────────────────────

/** The yes/no marks. `job` = what proves it happened on a job; `schedule` = what proves it is set up. */
export function markFields(kind: BadgeKind, subject: 'job' | 'schedule'): FieldMap[] {
    const job = subject === 'job';
    switch (kind) {
        case 'workflow': return [
            f('Custom workflow', 'Yes', 'new: hasWorkflow on the leg', job
                ? 'JobWorkflowStep.JobId (steps: TemplateDetailId → tucEventTemplateDetail, done = CompletedAt)'
                : 'tucEventTemplate where ucetIsActive = 1 and ucetClientId = the schedule\'s client and/or ucetSpeedId = the leg\'s service', 'new',
            {onCard: true, rule: 'Custom = a template for this client, this service, or both (same order as WorkflowResolutionService). The tenant default template does not count. Scan, photo and signature are steps inside it.'}),
        ];
        case 'automation': return [
            f('Automation', 'Yes', 'new: hasAutomation on the leg', job
                ? 'AutomationExecutionLog.JobId (RuleName, ExecutedDate, Success)'
                : 'AutomationRules where IsActive = 1 and IsDeleted = 0 and the client and service match (AllCustomers / CustomerIds, AllSpeeds / SpeedIds)', 'new',
            {onCard: true, rule: 'Yes when at least one rule matches. Rules key on client and service, never on a schedule, so a schedule leg matches through its client and service.'}),
        ];
        case 'notification': return [
            f('Notification', 'Yes', 'new: hasNotification on the leg', job
                ? 'tucEvent.ucevJobID with ucevNotificationSent, or an AutomationExecutionLog row whose rule has a send action'
                : 'JobStatusNotification (ClientID, Active), or AutomationActions with an email / text ActionType on a matching rule', 'new',
            {onCard: true, rule: 'Two places can message someone: status notifications per client, and automation actions. Yes when either exists.'}),
        ];
        case 'tote': return [
            f('Totes', 'Yes', 'new: totes on the leg', job
                ? 'tblLinehaulToteItem.SourceJobId → tblLinehaulTote (ToteBarcode, LinehaulRunId, IsClosed)'
                : 'no schedule setting: totes exist only once items are scanned', job ? 'new' : 'optional',
            {onCard: true, rule: job ? 'Count = totes holding an item of this job that has not been removed (RemovedAt is null).' : 'Shown on a job only.'}),
        ];
        case 'exception': return [
            f('Problem', 'Yes', 'new: item counts per shipment', 'tblLinehaulToteItem counted against the job\'s items (RVW_stpRoutedShipmentDetail does this count today)', 'new',
                {onCard: true, rule: 'Yes when fewer items are in totes than the job holds.'}),
        ];
        default: return [];
    }
}
