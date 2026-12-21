/*
 * OpenDarkGrave - Logiciel de gravure laser open-source
 * 
 * Copyright (C) 2026 LeSireDeGrave (Pinel S.)
 * 
 * Ce programme est un logiciel libre : vous pouvez le redistribuer
 * et/ou le modifier selon les termes de la GNU General Public License
 * telle que publiée par la Free Software Foundation, version 3 ou
 * (à votre choix) toute version ultérieure.
 * 
 * Ce programme est distribué dans l'espoir qu'il sera utile,
 * mais SANS AUCUNE GARANTIE ; sans même la garantie implicite de
 * COMMERCIALISATION ou d'ADAPTATION À UN OBJET PARTICULIER.
 * Consultez la GNU General Public License pour plus de détails.
 * 
 * Vous avez dû recevoir une copie de la GNU General Public License
 * avec ce programme. Si ce n'est pas le cas, consultez :
 * <https://www.gnu.org/licenses/gpl-3.0.html>.
 */

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Text.Json.Serialization;

namespace OpenDarkLivery.Candidate.Core;

// ============================================
// Interface ILayer (CORRIGÉE)
// ============================================

public interface ILayer : INotifyPropertyChanged
{
    Guid Id { get; }
    string Name { get; set; }
    string Color { get; set; }

    bool IsVisible { get; set; }
    bool IsLocked { get; set; }
    bool? ExportVisibility { get; set; }
    bool IsVisibleForExport => ExportVisibility ?? IsVisible;
    string? BrowserFolder { get; set; }




    ObservableCollection<IShape> Shapes { get; }
    
    // Méthodes de gestion des formes
    void AddShape(IShape shape);
    void RemoveShape(IShape shape);
    void ClearShapes();
}

// ============================================
// Implémentation du calque
// ============================================

public sealed class Layer : ILayer
{
    private LayerFill? _fill;
    internal LayerFill? Fill
    {
        get => _fill;
        set
        {
            value?.Validate();
            _fill = value;
            OnPropertyChanged(nameof(Fill));
        }
    }

    private string _name;
    private string _color;
    private bool _isVisible;
    private bool _isLocked;
    private bool? _exportVisibility;
    private string? _browserFolder;

    public event PropertyChangedEventHandler? PropertyChanged;

    public Layer(string name, string color = "#E25555", Guid? id = null)
    {
        Id = id ?? Guid.NewGuid();
        _name = name;
        _color = color;
        _isVisible = true;
        _isLocked = false;
        Shapes = new ControlledCollection<IShape>();
    }

    public Guid Id { get; }



    public string Name
    {
        get => _name;
        set
        {
            if (_name != value)
            {
                _name = value;
                OnPropertyChanged(nameof(Name));
            }
        }
    }

    public string Color
    {
        get => _color;
        set
        {
            if (_color != value)
            {
                _color = value;
                OnPropertyChanged(nameof(Color));
            }
        }
    }

    public bool IsVisible
    {
        get => _isVisible;
        set
        {
            if (_isVisible != value)
            {
                _isVisible = value;
                OnPropertyChanged(nameof(IsVisible));
            }
        }
    }

    public bool IsLocked
    {
        get => _isLocked;
        set
        {
            if (_isLocked != value)
            {
                _isLocked = value;
                OnPropertyChanged(nameof(IsLocked));
            }
        }
    }

    public bool? ExportVisibility
    {
        get => _exportVisibility;
        set
        {
            if (_exportVisibility == value) return;
            _exportVisibility = value;
            OnPropertyChanged(nameof(ExportVisibility));
        }
    }

    public string? BrowserFolder
    {
        get => _browserFolder;
        set
        {
            if (_browserFolder == value) return;
            _browserFolder = value;
            OnPropertyChanged(nameof(BrowserFolder));
        }
    }









    public ObservableCollection<IShape> Shapes { get; }

    public void AddShape(IShape shape)
    {
        if (shape == null)
            throw new ArgumentNullException(nameof(shape));
        Shapes.Add(shape);
    }

    public void RemoveShape(IShape shape)
    {
        if (shape == null)
            throw new ArgumentNullException(nameof(shape));
        Shapes.Remove(shape);
    }

    public void ClearShapes() => Shapes.Clear();

    private void OnPropertyChanged(string propertyName) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    // ============================================
    // Sérialisation
    // ============================================

    public LayerData ToData() => new()
    {
        Name = this.Name,
        Color = this.Color,
        Id = Id,
        
        IsVisible = this.IsVisible,
        IsLocked = this.IsLocked,
        
        
        
        
        ShapeCount = this.Shapes.Count
    };

    public static Layer FromData(LayerData data) => new(data.Name, data.Color, data.Id == Guid.Empty ? null : data.Id)
    {
        IsVisible = data.IsVisible,
        IsLocked = data.IsLocked,
        
        
        
        
        };
}

// ============================================
// Classe de données pour la sérialisation
// ============================================

public sealed class LayerData
{
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string Color { get; set; } = "#FF0000";

    public bool IsVisible { get; set; } = true;
    public bool IsLocked { get; set; } = false;




    public int ShapeCount { get; set; }
}
