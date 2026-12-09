using System;
using Sim.Content;

namespace Sim.Core
{
    public sealed class TerrainNavigation : IRegionalNavigation
    {
        private sealed class RegionView : INavigationRegion
        {
            private readonly TerrainNavigation navigation;
            private readonly int regionX, regionY;
            private readonly ushort profile;

            internal RegionView(TerrainNavigation navigation, int regionX, int regionY, ushort profile)
            {
                this.navigation = navigation;
                this.regionX = regionX;
                this.regionY = regionY;
                this.profile = profile;
            }

            public ushort EntryCost(int cell) => navigation.Cost(new NavigationCell(regionX, regionY, cell), profile);

            public bool CanCross(int from, int to) => navigation.CanCross(
                new NavigationCell(regionX, regionY, from), new NavigationCell(regionX, regionY, to), profile);
        }

        private readonly Simulation world;
        private readonly TerrainCosts costs;
        private readonly Func<int, int, TerrainProfile> baseProfile;
        private readonly Func<Locomotion, NavigationCell, NavigationCell, bool> allowsTransition;

        public uint Revision => world.TerrainRevision;
        public bool IsReady => world.HasTerrain;
        public uint RegionRevision(int x, int y) => world.NavigationRegionRevision(x, y);
        public bool IsRegionReady(int x, int y) => world.IsNavigationRegionReady(x, y);

        // The profile lookup and transition predicate describe immutable authored
        // data for this view. Coordinates passed to baseProfile are centimeters.
        public TerrainNavigation(Simulation world, TerrainCosts costs, Func<int, int, TerrainProfile> baseProfile,
            Func<Locomotion, NavigationCell, NavigationCell, bool> allowsTransition)
        {
            this.world = world ?? throw new ArgumentNullException(nameof(world));
            this.costs = costs ?? throw new ArgumentNullException(nameof(costs));
            this.baseProfile = baseProfile ?? throw new ArgumentNullException(nameof(baseProfile));
            this.allowsTransition = allowsTransition ?? throw new ArgumentNullException(nameof(allowsTransition));
            if (!world.HasTerrain)
                throw new InvalidOperationException("Navigation requires terrain.");
        }

        public INavigationRegion Region(int x, int y, ushort profile) => new RegionView(this, x, y, profile);

        public bool CanCrossPortal(NavigationPortal portal, ushort profile) => CanCross(portal.From, portal.To, profile);

        private ushort Cost(NavigationCell cell, ushort profile)
        {
            if (!IsRegionReady(cell.RegionX, cell.RegionY) || profile >= TerrainCosts.LocomotionCount || !TryCenter(cell, out int x, out int y) ||
                (world.GetSurface(x, y).Flags & SurfaceFlags.BlocksMovement) != 0) return 0;
            return costs.EntryCost(baseProfile(x, y), (Locomotion)profile);
        }

        private bool CanCross(NavigationCell from, NavigationCell to, ushort profile)
        {
            return IsRegionReady(from.RegionX, from.RegionY) && IsRegionReady(to.RegionX, to.RegionY) && profile < TerrainCosts.LocomotionCount
                && TryCenter(from, out int x, out int y) && TryCenter(to, out int nextX, out int nextY)
                && Math.Abs((long)nextX - x) + Math.Abs((long)nextY - y) == FlowField.CellCm
                && costs.EntryCost(baseProfile(x, y), (Locomotion)profile) != 0
                && costs.EntryCost(baseProfile(nextX, nextY), (Locomotion)profile) != 0
                && allowsTransition((Locomotion)profile, from, to)
                && world.CanNavigateBetween(x, y, nextX, nextY);
        }

        private bool TryCenter(NavigationCell cell, out int x, out int y)
        {
            long centerX = (long)cell.RegionX * Heightfield.TileCm
                + cell.Cell % FlowField.Side * FlowField.CellCm + FlowField.CellCm / 2;
            long centerY = (long)cell.RegionY * Heightfield.TileCm
                + cell.Cell / FlowField.Side * FlowField.CellCm + FlowField.CellCm / 2;
            x = y = 0;
            if (centerX < 0 || centerX >= world.WidthCm || centerY < 0 || centerY >= world.HeightCm)
                return false;
            x = (int)centerX;
            y = (int)centerY;
            return true;
        }
    }
}
