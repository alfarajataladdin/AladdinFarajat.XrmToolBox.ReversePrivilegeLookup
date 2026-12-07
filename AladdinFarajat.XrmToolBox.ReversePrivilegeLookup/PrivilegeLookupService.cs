using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;

namespace AladdinFarajat.XrmToolBox.ReversePrivilegeLookup
{
    public class PrivilegeItem
    {
        public Guid PrivilegeId { get; set; }
        public string Name { get; set; }
        public string EntityLogicalName { get; set; } // "none" for Miscellaneous privileges
        public string DisplayLabel => EntityLogicalName == "none"
            ? $"[Misc] {Name}"
            : $"{EntityLogicalName} — {Name}";
    }

    public class RoleMatch
    {
        public Guid RootRoleId { get; set; }
        public string RoleName { get; set; }
        public int DepthMask { get; set; }
        public string AccessDepth { get; set; }
    }

    public class EffectiveUserMatch
    {
        public Guid UserId { get; set; }
        public string FullName { get; set; }
        public string DomainName { get; set; }
        public string BusinessUnit { get; set; }
        public string AssignmentSource { get; set; } // "Direct Role" or "Team: <Name>"
    }

    public class PrivilegeLookupService
    {
        // Universal template ID for System Administrator across all languages
        private static readonly Guid SysAdminTemplateId = new Guid("627090ff-40a3-4053-8790-584edc5be201");

        public List<PrivilegeItem> LoadAllPrivileges(IOrganizationService service)
        {
            // 1. Map privilegeid -> entity logical name via privilegeobjecttypecodes
            var otcQuery = new QueryExpression("privilegeobjecttypecodes")
            {
                ColumnSet = new ColumnSet("privilegeid", "objecttypecode"),
                PageInfo = new PagingInfo { Count = 5000, PageNumber = 1 }
            };

            var privToEntity = new Dictionary<Guid, string>();
            while (true)
            {
                var otcPage = service.RetrieveMultiple(otcQuery);
                foreach (var row in otcPage.Entities)
                {
                    var pId = ExtractGuid(row, "privilegeid");
                    var entity = row.Contains("objecttypecode") ? row["objecttypecode"]?.ToString() : null;

                    if (pId != Guid.Empty && !string.IsNullOrEmpty(entity) && !privToEntity.ContainsKey(pId))
                    {
                        privToEntity[pId] = entity;
                    }
                }
                if (!otcPage.MoreRecords) break;
                otcQuery.PageInfo.PageNumber++;
                otcQuery.PageInfo.PagingCookie = otcPage.PagingCookie;
            }

            // 2. Fetch all privileges
            var privQuery = new QueryExpression("privilege")
            {
                ColumnSet = new ColumnSet("privilegeid", "name"),
                PageInfo = new PagingInfo { Count = 5000, PageNumber = 1 }
            };

            var list = new List<PrivilegeItem>();
            while (true)
            {
                var privPage = service.RetrieveMultiple(privQuery);
                foreach (var p in privPage.Entities)
                {
                    privToEntity.TryGetValue(p.Id, out string entityName);
                    list.Add(new PrivilegeItem
                    {
                        PrivilegeId = p.Id,
                        Name = p.GetAttributeValue<string>("name"),
                        EntityLogicalName = string.IsNullOrEmpty(entityName) ? "none" : entityName
                    });
                }
                if (!privPage.MoreRecords) break;
                privQuery.PageInfo.PageNumber++;
                privQuery.PageInfo.PagingCookie = privPage.PagingCookie;
            }

            return list.OrderBy(x => x.EntityLogicalName).ThenBy(x => x.Name).ToList();
        }

        public List<RoleMatch> FindRolesForPrivilege(IOrganizationService service, Guid privilegeId)
        {
            // 1. Load all visible Security Roles (both root BU and child BU clones)
            //    and map each one back to its Root Role ID (parentrootroleid ?? roleid)
            var roleQuery = new QueryExpression("role")
            {
                ColumnSet = new ColumnSet("roleid", "name", "roletemplateid", "parentrootroleid"),
                PageInfo = new PagingInfo { Count = 5000, PageNumber = 1 }
            };

            var rootRoles = new Dictionary<Guid, Entity>();
            while (true)
            {
                var rolePage = service.RetrieveMultiple(roleQuery);
                foreach (var r in rolePage.Entities)
                {
                    var parentId = ExtractGuid(r, "parentrootroleid");
                    var effectiveRootId = parentId != Guid.Empty ? parentId : r.Id;

                    // Prefer the true root record if present, otherwise keep the child BU clone
                    if (!rootRoles.ContainsKey(effectiveRootId) || parentId == Guid.Empty)
                    {
                        rootRoles[effectiveRootId] = r;
                    }
                }
                if (!rolePage.MoreRecords) break;
                roleQuery.PageInfo.PageNumber++;
                roleQuery.PageInfo.PagingCookie = rolePage.PagingCookie;
            }

            // 2. Query roleprivileges intersect for the selected privilegeid
            var rpQuery = new QueryExpression("roleprivileges")
            {
                ColumnSet = new ColumnSet("roleid", "privilegedepthmask"),
                PageInfo = new PagingInfo { Count = 5000, PageNumber = 1 }
            };
            rpQuery.Criteria.AddCondition("privilegeid", ConditionOperator.Equal, privilegeId);

            var matches = new List<RoleMatch>();
            while (true)
            {
                var rpPage = service.RetrieveMultiple(rpQuery);
                foreach (var rp in rpPage.Entities)
                {
                    var roleId = ExtractGuid(rp, "roleid");
                    if (roleId != Guid.Empty && rootRoles.TryGetValue(roleId, out Entity roleEntity))
                    {
                        int mask = rp.GetAttributeValue<int?>("privilegedepthmask") ?? 0;
                        matches.Add(new RoleMatch
                        {
                            RootRoleId = roleId,
                            RoleName = roleEntity.GetAttributeValue<string>("name") ?? "(Unnamed Role)",
                            DepthMask = mask,
                            AccessDepth = DecodeDepth(mask)
                        });
                    }
                }
                if (!rpPage.MoreRecords) break;
                rpQuery.PageInfo.PageNumber++;
                rpQuery.PageInfo.PagingCookie = rpPage.PagingCookie;
            }

            // 3. Always include System Administrator (implicit Organization-level access on all privileges)
            var sysAdminEntry = rootRoles.FirstOrDefault(kvp =>
            {
                var r = kvp.Value;
                var tplId = ExtractGuid(r, "roletemplateid");
                var name = r.GetAttributeValue<string>("name") ?? "";
                return tplId == SysAdminTemplateId
                    || name.Equals("System Administrator", StringComparison.OrdinalIgnoreCase)
                    || name == "مسؤول النظام";
            });

            if (sysAdminEntry.Key != Guid.Empty && !matches.Any(m => m.RootRoleId == sysAdminEntry.Key))
            {
                matches.Add(new RoleMatch
                {
                    RootRoleId = sysAdminEntry.Key,
                    RoleName = sysAdminEntry.Value.GetAttributeValue<string>("name") ?? "System Administrator",
                    DepthMask = 8,
                    AccessDepth = "Organization (Global - Implicit)"
                });
            }

            return matches.OrderByDescending(r => r.DepthMask).ThenBy(r => r.RoleName).ToList();
        }

        public List<EffectiveUserMatch> FindUsersForRootRole(IOrganizationService service, Guid rootRoleId)
        {
            // Find root role + all child Business Unit role clones
            var roleQuery = new QueryExpression("role") { ColumnSet = new ColumnSet("roleid") };
            var filter = new FilterExpression(LogicalOperator.Or);
            filter.AddCondition("roleid", ConditionOperator.Equal, rootRoleId);
            filter.AddCondition("parentrootroleid", ConditionOperator.Equal, rootRoleId);
            roleQuery.Criteria.AddFilter(filter);

            var allRoleIds = service.RetrieveMultiple(roleQuery).Entities.Select(e => (object)e.Id).ToArray();
            if (allRoleIds.Length == 0) return new List<EffectiveUserMatch>();

            var users = new List<EffectiveUserMatch>();

            // A. Direct role assignments (systemuserroles)
            var directQuery = new QueryExpression("systemuser")
            {
                ColumnSet = new ColumnSet("fullname", "domainname", "businessunitid"),
                Distinct = true
            };
            directQuery.Criteria.AddCondition("isdisabled", ConditionOperator.Equal, false);

            var surLink = directQuery.AddLink("systemuserroles", "systemuserid", "systemuserid");
            surLink.LinkCriteria.AddCondition("roleid", ConditionOperator.In, allRoleIds);

            foreach (var u in service.RetrieveMultiple(directQuery).Entities)
            {
                users.Add(new EffectiveUserMatch
                {
                    UserId = u.Id,
                    FullName = u.GetAttributeValue<string>("fullname"),
                    DomainName = u.GetAttributeValue<string>("domainname"),
                    BusinessUnit = u.GetAttributeValue<EntityReference>("businessunitid")?.Name ?? "",
                    AssignmentSource = "Direct Role"
                });
            }

            // B. Team-inherited role assignments (teamroles -> teammembership)
            var teamQuery = new QueryExpression("systemuser")
            {
                ColumnSet = new ColumnSet("fullname", "domainname", "businessunitid"),
                Distinct = true
            };
            teamQuery.Criteria.AddCondition("isdisabled", ConditionOperator.Equal, false);

            var tmLink = teamQuery.AddLink("teammembership", "systemuserid", "systemuserid");
            var teamLink = tmLink.AddLink("team", "teamid", "teamid");
            teamLink.EntityAlias = "t";
            teamLink.Columns = new ColumnSet("name");

            var trLink = teamLink.AddLink("teamroles", "teamid", "teamid");
            trLink.LinkCriteria.AddCondition("roleid", ConditionOperator.In, allRoleIds);

            foreach (var u in service.RetrieveMultiple(teamQuery).Entities)
            {
                string teamName = u.GetAttributeValue<AliasedValue>("t.name")?.Value?.ToString() ?? "Unknown Team";
                users.Add(new EffectiveUserMatch
                {
                    UserId = u.Id,
                    FullName = u.GetAttributeValue<string>("fullname"),
                    DomainName = u.GetAttributeValue<string>("domainname"),
                    BusinessUnit = u.GetAttributeValue<EntityReference>("businessunitid")?.Name ?? "",
                    AssignmentSource = $"Team: {teamName}"
                });
            }

            return users.OrderBy(u => u.FullName).ThenBy(u => u.AssignmentSource).ToList();
        }

        private Guid ExtractGuid(Entity entity, string attributeName)
        {
            if (!entity.Contains(attributeName) || entity[attributeName] == null)
                return Guid.Empty;

            object val = entity[attributeName];
            if (val is Guid g) return g;
            if (val is EntityReference er) return er.Id;
            if (val is AliasedValue av)
            {
                if (av.Value is Guid ag) return ag;
                if (av.Value is EntityReference aer) return aer.Id;
            }
            return Guid.Empty;
        }

        private string DecodeDepth(int mask)
        {
            switch (mask)
            {
                case 1: return "User (Basic)";
                case 2: return "Business Unit (Local)";
                case 4: return "Parent: Child BUs (Deep)";
                case 8: return "Organization (Global)";
                default: return $"Custom ({mask})";
            }
        }
    }
}