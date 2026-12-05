@description('The location for the resource(s) to be deployed.')
param location string = resourceGroup().location

param sku string = 'Standard'

resource messaging 'Microsoft.ServiceBus/namespaces@2024-01-01' = {
  name: 'cb-dev-sbns-${take(uniqueString(resourceGroup().id), 6)}'
  location: location
  properties: {
    disableLocalAuth: true
    publicNetworkAccess: 'Enabled'
  }
  sku: {
    name: sku
  }
  tags: {
    'aspire-resource-name': 'messaging'
    app: 'carebridge'
    'cost-center': 'carebridge-portfolio'
    env: 'dev'
    owner: 'artemsemdev'
  }
}

resource care_management_case_opened_v1 'Microsoft.ServiceBus/namespaces/topics@2024-01-01' = {
  name: 'carebridge.care-management.case-opened.v1'
  parent: messaging
}

resource care_management_case_opened_v1_audit 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'audit'
  parent: care_management_case_opened_v1
}

resource care_management_case_opened_v1_insights 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'insights'
  parent: care_management_case_opened_v1
}

resource care_management_case_status_changed_v1 'Microsoft.ServiceBus/namespaces/topics@2024-01-01' = {
  name: 'carebridge.care-management.case-status-changed.v1'
  parent: messaging
}

resource care_management_case_status_changed_v1_audit 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'audit'
  parent: care_management_case_status_changed_v1
}

resource care_management_case_status_changed_v1_insights 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'insights'
  parent: care_management_case_status_changed_v1
}

resource care_management_care_plan_activated_v1 'Microsoft.ServiceBus/namespaces/topics@2024-01-01' = {
  name: 'carebridge.care-management.care-plan-activated.v1'
  parent: messaging
}

resource care_management_care_plan_activated_v1_audit 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'audit'
  parent: care_management_care_plan_activated_v1
}

resource care_management_care_plan_activated_v1_insights 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'insights'
  parent: care_management_care_plan_activated_v1
}

resource care_management_milestone_completed_v1 'Microsoft.ServiceBus/namespaces/topics@2024-01-01' = {
  name: 'carebridge.care-management.milestone-completed.v1'
  parent: messaging
}

resource care_management_milestone_completed_v1_audit 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'audit'
  parent: care_management_milestone_completed_v1
}

resource care_management_milestone_completed_v1_insights 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'insights'
  parent: care_management_milestone_completed_v1
}

resource care_management_milestone_skipped_v1 'Microsoft.ServiceBus/namespaces/topics@2024-01-01' = {
  name: 'carebridge.care-management.milestone-skipped.v1'
  parent: messaging
}

resource care_management_milestone_skipped_v1_audit 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'audit'
  parent: care_management_milestone_skipped_v1
}

resource care_management_milestone_skipped_v1_insights 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'insights'
  parent: care_management_milestone_skipped_v1
}

resource care_management_milestone_missed_v1 'Microsoft.ServiceBus/namespaces/topics@2024-01-01' = {
  name: 'carebridge.care-management.milestone-missed.v1'
  parent: messaging
}

resource care_management_milestone_missed_v1_monitoring 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'monitoring'
  parent: care_management_milestone_missed_v1
}

resource care_management_milestone_missed_v1_audit 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'audit'
  parent: care_management_milestone_missed_v1
}

resource care_management_milestone_missed_v1_insights 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'insights'
  parent: care_management_milestone_missed_v1
}

resource coordination_task_completed_v1 'Microsoft.ServiceBus/namespaces/topics@2024-01-01' = {
  name: 'carebridge.coordination.task-completed.v1'
  parent: messaging
}

resource coordination_task_completed_v1_care_management 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'care-management'
  parent: coordination_task_completed_v1
}

resource coordination_task_completed_v1_audit 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'audit'
  parent: coordination_task_completed_v1
}

resource coordination_task_completed_v1_insights 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'insights'
  parent: coordination_task_completed_v1
}

resource coordination_appointment_completed_v1 'Microsoft.ServiceBus/namespaces/topics@2024-01-01' = {
  name: 'carebridge.coordination.appointment-completed.v1'
  parent: messaging
}

resource coordination_appointment_completed_v1_care_management 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'care-management'
  parent: coordination_appointment_completed_v1
}

resource coordination_appointment_completed_v1_audit 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'audit'
  parent: coordination_appointment_completed_v1
}

resource coordination_appointment_completed_v1_insights 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'insights'
  parent: coordination_appointment_completed_v1
}

resource monitoring_observation_recorded_v1 'Microsoft.ServiceBus/namespaces/topics@2024-01-01' = {
  name: 'carebridge.monitoring.observation-recorded.v1'
  parent: messaging
}

resource monitoring_observation_recorded_v1_audit 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'audit'
  parent: monitoring_observation_recorded_v1
}

resource monitoring_observation_recorded_v1_insights 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'insights'
  parent: monitoring_observation_recorded_v1
}

resource monitoring_alert_raised_v1 'Microsoft.ServiceBus/namespaces/topics@2024-01-01' = {
  name: 'carebridge.monitoring.alert-raised.v1'
  parent: messaging
}

resource monitoring_alert_raised_v1_audit 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'audit'
  parent: monitoring_alert_raised_v1
}

resource monitoring_alert_raised_v1_coordination 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'coordination'
  parent: monitoring_alert_raised_v1
}

resource monitoring_alert_raised_v1_notifications 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'notifications'
  parent: monitoring_alert_raised_v1
}

resource monitoring_alert_raised_v1_bff 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'bff'
  parent: monitoring_alert_raised_v1
}

resource monitoring_alert_raised_v1_insights 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'insights'
  parent: monitoring_alert_raised_v1
}

resource monitoring_alert_acknowledged_v1 'Microsoft.ServiceBus/namespaces/topics@2024-01-01' = {
  name: 'carebridge.monitoring.alert-acknowledged.v1'
  parent: messaging
}

resource monitoring_alert_acknowledged_v1_audit 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'audit'
  parent: monitoring_alert_acknowledged_v1
}

resource monitoring_alert_acknowledged_v1_bff 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'bff'
  parent: monitoring_alert_acknowledged_v1
}

resource monitoring_alert_acknowledged_v1_insights 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'insights'
  parent: monitoring_alert_acknowledged_v1
}

resource monitoring_alert_resolved_v1 'Microsoft.ServiceBus/namespaces/topics@2024-01-01' = {
  name: 'carebridge.monitoring.alert-resolved.v1'
  parent: messaging
}

resource monitoring_alert_resolved_v1_audit 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'audit'
  parent: monitoring_alert_resolved_v1
}

resource monitoring_alert_resolved_v1_bff 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'bff'
  parent: monitoring_alert_resolved_v1
}

resource monitoring_alert_resolved_v1_insights 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'insights'
  parent: monitoring_alert_resolved_v1
}

resource monitoring_alert_escalated_v1 'Microsoft.ServiceBus/namespaces/topics@2024-01-01' = {
  name: 'carebridge.monitoring.alert-escalated.v1'
  parent: messaging
}

resource monitoring_alert_escalated_v1_notifications 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'notifications'
  parent: monitoring_alert_escalated_v1
}

resource monitoring_alert_escalated_v1_audit 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'audit'
  parent: monitoring_alert_escalated_v1
}

resource monitoring_alert_escalated_v1_bff 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'bff'
  parent: monitoring_alert_escalated_v1
}

resource monitoring_alert_escalated_v1_insights 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'insights'
  parent: monitoring_alert_escalated_v1
}

resource coordination_task_created_v1 'Microsoft.ServiceBus/namespaces/topics@2024-01-01' = {
  name: 'carebridge.coordination.task-created.v1'
  parent: messaging
}

resource coordination_task_created_v1_audit 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'audit'
  parent: coordination_task_created_v1
}

resource coordination_task_created_v1_bff 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'bff'
  parent: coordination_task_created_v1
}

resource coordination_task_created_v1_insights 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'insights'
  parent: coordination_task_created_v1
}

resource coordination_task_assigned_v1 'Microsoft.ServiceBus/namespaces/topics@2024-01-01' = {
  name: 'carebridge.coordination.task-assigned.v1'
  parent: messaging
}

resource coordination_task_assigned_v1_audit 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'audit'
  parent: coordination_task_assigned_v1
}

resource coordination_task_assigned_v1_bff 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'bff'
  parent: coordination_task_assigned_v1
}

resource coordination_task_assigned_v1_insights 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'insights'
  parent: coordination_task_assigned_v1
}

resource coordination_task_status_changed_v1 'Microsoft.ServiceBus/namespaces/topics@2024-01-01' = {
  name: 'carebridge.coordination.task-status-changed.v1'
  parent: messaging
}

resource coordination_task_status_changed_v1_audit 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'audit'
  parent: coordination_task_status_changed_v1
}

resource coordination_task_status_changed_v1_bff 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'bff'
  parent: coordination_task_status_changed_v1
}

resource coordination_task_status_changed_v1_insights 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'insights'
  parent: coordination_task_status_changed_v1
}

resource coordination_appointment_booked_v1 'Microsoft.ServiceBus/namespaces/topics@2024-01-01' = {
  name: 'carebridge.coordination.appointment-booked.v1'
  parent: messaging
}

resource coordination_appointment_booked_v1_audit 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'audit'
  parent: coordination_appointment_booked_v1
}

resource coordination_appointment_booked_v1_insights 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'insights'
  parent: coordination_appointment_booked_v1
}

resource coordination_appointment_status_changed_v1 'Microsoft.ServiceBus/namespaces/topics@2024-01-01' = {
  name: 'carebridge.coordination.appointment-status-changed.v1'
  parent: messaging
}

resource coordination_appointment_status_changed_v1_audit 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'audit'
  parent: coordination_appointment_status_changed_v1
}

resource coordination_appointment_status_changed_v1_insights 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'insights'
  parent: coordination_appointment_status_changed_v1
}

resource coordination_appointment_missed_v1 'Microsoft.ServiceBus/namespaces/topics@2024-01-01' = {
  name: 'carebridge.coordination.appointment-missed.v1'
  parent: messaging
}

resource coordination_appointment_missed_v1_audit 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'audit'
  parent: coordination_appointment_missed_v1
}

resource coordination_appointment_missed_v1_notifications 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'notifications'
  parent: coordination_appointment_missed_v1
}

resource coordination_appointment_missed_v1_insights 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'insights'
  parent: coordination_appointment_missed_v1
}

resource notifications_notification_sent_v1 'Microsoft.ServiceBus/namespaces/topics@2024-01-01' = {
  name: 'carebridge.notifications.notification-sent.v1'
  parent: messaging
}

resource notifications_notification_sent_v1_audit 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'audit'
  parent: notifications_notification_sent_v1
}

resource notifications_notification_sent_v1_bff 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'bff'
  parent: notifications_notification_sent_v1
}

resource notifications_notification_sent_v1_insights 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'insights'
  parent: notifications_notification_sent_v1
}

resource audit_patient_record_accessed_v1 'Microsoft.ServiceBus/namespaces/topics@2024-01-01' = {
  name: 'carebridge.audit.patient-record-accessed.v1'
  parent: messaging
}

resource audit_patient_record_accessed_v1_audit 'Microsoft.ServiceBus/namespaces/topics/subscriptions@2024-01-01' = {
  name: 'audit'
  parent: audit_patient_record_accessed_v1
}

output serviceBusEndpoint string = messaging.properties.serviceBusEndpoint

output serviceBusHostName string = split(replace(messaging.properties.serviceBusEndpoint, 'https://', ''), ':')[0]

output name string = messaging.name

output id string = messaging.id